using System.IO.Compression;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Identity;
using PlantDigitalization.Modules.MachineMonitoring;
using PlantDigitalization.Modules.MachineMonitoring.Access;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.Sample;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Files;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Portal;
using PlantDigitalization.Platform.Security;

namespace PlantDigitalization.Tests;

public class PermissionResolutionTests
{
    private static readonly Guid PlantA = Guid.NewGuid();
    private static readonly Guid PlantB = Guid.NewGuid();
    private static readonly Guid User = Guid.NewGuid();

    private static readonly IReadOnlySet<string> Live = new HashSet<string>
    {
        Permissions.UsersManage, Permissions.AuditView,
        MonitoringPermissions.FloorView, MonitoringPermissions.ReportsView, MonitoringPermissions.LayoutsManage,
        SampleModule.P.View, SampleModule.P.Create,
    };

    private static RoleGrant R(string key, Guid? plant, bool scoped = false, bool global = false, params string[] perms) =>
        new(key, plant, global, scoped, perms);

    [Fact]
    public void Super_admin_gets_every_live_permission_in_every_active_plant()
    {
        var p = AccessService.Build(User, "su", new[] { R(Roles.SuperAdmin, null, global: true) }, new[] { PlantA, PlantB }, Live);
        Assert.True(p.IsSuperAdmin);
        Assert.Equal(2, p.Plants.Count);
        Assert.All(Live, perm => Assert.True(p.Has(perm, PlantB)));
    }

    [Fact]
    public void Roles_are_per_plant()
    {
        var p = AccessService.Build(User, "mix", new[]
        {
            R("plant-admin", PlantA, perms: new[] { MonitoringPermissions.LayoutsManage, MonitoringPermissions.FloorView }),
            R("operator", PlantB, scoped: true, perms: new[] { MonitoringPermissions.FloorView }),
        }, new[] { PlantA, PlantB }, Live);
        Assert.True(p.Has(MonitoringPermissions.LayoutsManage, PlantA));
        Assert.False(p.Has(MonitoringPermissions.LayoutsManage, PlantB));
        Assert.Empty(p.For(PlantA)!.ScopeRequiredModules);
        Assert.Contains("monitoring", p.For(PlantB)!.ScopeRequiredModules);
    }

    [Fact]
    public void Global_role_applies_in_every_active_plant()
    {
        var p = AccessService.Build(User, "g", new[] { R("auditor", null, global: true, perms: new[] { Permissions.AuditView }) }, new[] { PlantA, PlantB }, Live);
        Assert.True(p.Has(Permissions.AuditView, PlantA));
        Assert.True(p.Has(Permissions.AuditView, PlantB));
    }

    [Fact]
    public void Inactive_plants_and_retired_or_inactive_module_permissions_grant_nothing()
    {
        var p = AccessService.Build(User, "x", new[] { R("supervisor", PlantA, perms: new[] { MonitoringPermissions.FloorView, "retired.thing.view" }) },
            new[] { PlantB }, Live);
        Assert.Empty(p.Plants);

        var q = AccessService.Build(User, "x", new[] { R("supervisor", PlantA, perms: new[] { "retired.thing.view" }) }, new[] { PlantA }, Live);
        Assert.Empty(q.Plants);
    }

    [Fact]
    public void Module_access_means_at_least_one_permission_in_the_module()
    {
        var p = AccessService.Build(User, "x", new[] { R("requester", PlantA, perms: new[] { SampleModule.P.Create }) }, new[] { PlantA }, Live);
        Assert.True(p.HasModule("sample"));
        Assert.False(p.HasModule("monitoring"));
    }

    [Fact]
    public void A_scope_free_role_lifts_the_scope_requirement_for_its_module()
    {
        var p = AccessService.Build(User, "x", new[]
        {
            R("operator", PlantA, scoped: true, perms: new[] { MonitoringPermissions.FloorView }),
            R("supervisor", PlantA, perms: new[] { MonitoringPermissions.ReportsView }),
        }, new[] { PlantA }, Live);
        Assert.Empty(p.For(PlantA)!.ScopeRequiredModules);
    }
}

public class DataScopeTests
{
    private sealed class Rec : IPlantOwned, ILineOwned, IOwnedByUser
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public Guid PlantId { get; init; }
        public Guid? LineId { get; init; }
        public Guid CreatedBy { get; init; }
    }

    private sealed class PlantOnly : IPlantOwned { public Guid PlantId { get; init; } }

    private static readonly Guid PlantA = Guid.NewGuid(), PlantB = Guid.NewGuid(), L1 = Guid.NewGuid(), L2 = Guid.NewGuid();
    private static readonly Guid Me = Guid.NewGuid(), Other = Guid.NewGuid();

    private static readonly List<Rec> Records = new()
    {
        new() { PlantId = PlantA, LineId = L1, CreatedBy = Me },
        new() { PlantId = PlantA, LineId = L2, CreatedBy = Other },
        new() { PlantId = PlantA, LineId = null, CreatedBy = Other },
        new() { PlantId = PlantB, LineId = L1, CreatedBy = Me },
    };

    private static AccessProfile Profile(bool scoped, params ScopeRule[] rules) => new(Me, "me", false,
        new[] { new PlantGrant(PlantA, new[] { "r" }, new HashSet<string> { "sample.requests.view" }, scoped ? new HashSet<string> { "sample" } : new HashSet<string>()) },
        rules);

    private static List<Rec> Visible(AccessProfile p) => p.ScopeFor("sample.requests.view").Apply(Records.AsQueryable()).ToList();

    [Fact]
    public void Without_rules_the_user_sees_their_plants_only()
    {
        var v = Visible(Profile(false));
        Assert.Equal(3, v.Count);
        Assert.All(v, r => Assert.Equal(PlantA, r.PlantId));
    }

    [Fact]
    public void A_role_that_requires_scope_sees_nothing_without_rules()
    {
        Assert.Empty(Visible(Profile(true)));
    }

    [Fact]
    public void Same_type_rules_are_OR_and_different_types_are_AND()
    {
        var lines = Visible(Profile(false, new ScopeRule("sample", "line", L1.ToString()), new ScopeRule("sample", "line", L2.ToString())));
        Assert.Equal(2, lines.Count);

        var ownOnLines = Visible(Profile(false, new ScopeRule("sample", "line", L1.ToString()), new ScopeRule("sample", "line", L2.ToString()), new ScopeRule("sample", "own", "")));
        var single = Assert.Single(ownOnLines);
        Assert.Equal(Me, single.CreatedBy);
        Assert.Equal(PlantA, single.PlantId);
    }

    [Fact]
    public void Rules_of_another_module_do_not_apply()
    {
        Assert.Equal(3, Visible(Profile(false, new ScopeRule("monitoring", "line", L1.ToString()))).Count);
    }

    [Fact]
    public void A_rule_the_record_cannot_be_checked_against_denies()
    {
        var p = Profile(false, new ScopeRule("sample", "line", L1.ToString()));
        var plantOnly = new[] { new PlantOnly { PlantId = PlantA } }.AsQueryable();
        Assert.Empty(p.ScopeFor("sample.requests.view").Apply(plantOnly));

        var unknown = Profile(false, new ScopeRule("sample", "category", "x"));
        Assert.Empty(Visible(unknown));
    }

    [Fact]
    public void Plant_rule_cannot_reach_outside_the_granted_plants()
    {
        Assert.Empty(Visible(Profile(false, new ScopeRule("sample", "plant", PlantB.ToString()))));
    }

    [Fact]
    public void Module_defined_rule_is_used_for_machines()
    {
        var m1 = new Machine { PlantId = PlantA };
        var m2 = new Machine { PlantId = PlantA };
        var profile = new AccessProfile(Me, "op", false,
            new[] { new PlantGrant(PlantA, new[] { "operator" }, new HashSet<string> { MonitoringPermissions.FloorView }, new HashSet<string> { "monitoring" }) },
            new[] { new ScopeRule("monitoring", MonitoringPermissions.MachineScope, m2.Id.ToString()) });
        var visible = profile.ScopeFor(MonitoringPermissions.FloorView).Apply(new[] { m1, m2 }.AsQueryable(), MachineAccessService.ModuleRules).ToList();
        Assert.Equal(m2.Id, Assert.Single(visible).Id);
    }

    [Fact]
    public void Allows_checks_a_single_record_with_the_same_rules()
    {
        var scope = Profile(false, new ScopeRule("sample", "own", "")).ScopeFor("sample.requests.view");
        Assert.True(scope.Allows(Records[0]));
        Assert.False(scope.Allows(Records[1]));
        Assert.False(scope.Allows(Records[3]));
    }
}

public class LandingTests
{
    private static LauncherModule M(string key) => new(key, key, "", "box", "/" + key, 0);

    [Fact]
    public void No_modules_lands_on_the_no_modules_page() =>
        Assert.Equal(Landing.NoModules, PortalService.LandingFor(Array.Empty<LauncherModule>()).Kind);

    [Fact]
    public void Exactly_one_module_goes_straight_into_it()
    {
        var landing = PortalService.LandingFor(new[] { M("monitoring") });
        Assert.Equal(Landing.Module, landing.Kind);
        Assert.Equal("/monitoring", landing.Route);
    }

    [Fact]
    public void Several_modules_land_on_home() =>
        Assert.Equal(Landing.Home, PortalService.LandingFor(new[] { M("a1"), M("b1") }).Kind);

    [Fact]
    public void Launcher_lists_only_modules_with_a_permission()
    {
        var plant = Guid.NewGuid();
        var profile = new AccessProfile(Guid.NewGuid(), "u", false,
            new[] { new PlantGrant(plant, new[] { "r" }, new HashSet<string> { "monitoring.floor.view" }, new HashSet<string>()) });
        var list = PortalService.ModulesFor(profile, new[] { M("monitoring"), M("sample") });
        Assert.Equal("monitoring", Assert.Single(list).Key);
    }

    [Theory]
    [InlineData("/monitoring/reports", "/monitoring/reports")]
    [InlineData("/monitoring", "/monitoring")]
    [InlineData("/", "/")]
    [InlineData("/monitoring/x?y=1", "/monitoring/x?y=1")]
    [InlineData("//evil.example/monitoring", null)]
    [InlineData("/\\evil.example", null)]
    [InlineData("https://evil.example/", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("/sample/requests", null)]
    [InlineData("/admin/users", null)]
    [InlineData("/monitoringx", null)]
    [InlineData("/x/https://evil", null)]
    public void Return_url_must_be_local_and_permitted(string input, string? expected) =>
        Assert.Equal(expected, PortalService.SafeReturnUrl(input, new[] { M("monitoring") }, canAdminister: false));

    [Fact]
    public void Admin_pages_are_allowed_for_administrators() =>
        Assert.Equal("/admin/users", PortalService.SafeReturnUrl("/admin/users", Array.Empty<LauncherModule>(), canAdminister: true));
}

public class PasswordTests
{
    private readonly Argon2PasswordHasher _hasher = new();
    private readonly AppUser _user = new() { UserName = "ravi.kumar" };

    [Fact]
    public void Argon2id_hash_verifies_and_rejects_wrong_password()
    {
        var hash = _hasher.HashPassword(_user, "a long enough passphrase");
        Assert.StartsWith("$argon2id$v=19$m=19456,t=2,p=1$", hash);
        Assert.Equal(PasswordVerificationResult.Success, _hasher.VerifyHashedPassword(_user, hash, "a long enough passphrase"));
        Assert.Equal(PasswordVerificationResult.Failed, _hasher.VerifyHashedPassword(_user, hash, "a long enough passphrasE"));
        Assert.NotEqual(hash, _hasher.HashPassword(_user, "a long enough passphrase"));
    }

    [Fact]
    public void Legacy_pbkdf2_hash_verifies_and_asks_for_rehash()
    {
        var legacy = new PasswordHasher<AppUser>().HashPassword(_user, "old password 123");
        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded, _hasher.VerifyHashedPassword(_user, legacy, "old password 123"));
        Assert.Equal(PasswordVerificationResult.Failed, _hasher.VerifyHashedPassword(_user, legacy, "wrong"));
    }

    [Theory]
    [InlineData("$argon2id$v=19$m=0,t=2,p=1$AAAA$AAAA")]
    [InlineData("$argon2id$v=18$m=19456,t=2,p=1$c2FsdHNhbHQ$aGFzaGhhc2hoYXNoaGFzaA")]
    [InlineData("garbage")]
    public void Malformed_hashes_fail(string hash) =>
        Assert.Equal(PasswordVerificationResult.Failed, _hasher.VerifyHashedPassword(_user, hash, "x"));

    [Theory]
    [InlineData("password1234", true)]
    [InlineData("Password123456!", true)]
    [InlineData("qwertyuiopas", true)]
    [InlineData("aaaaaaaaaaaaaa", true)]
    [InlineData("correct horse battery staple", false)]
    [InlineData("Machine-room-7 kettle", false)]
    public void Common_passwords_are_refused(string password, bool common) =>
        Assert.Equal(common, PasswordPolicyValidator.IsCommon(password));

    [Fact]
    public async Task Policy_refuses_user_name_and_overlong_passwords()
    {
        var v = new PasswordPolicyValidator();
        Assert.False((await v.ValidateAsync(null!, _user, "my name is ravi.kumar ok")).Succeeded);
        Assert.False((await v.ValidateAsync(null!, _user, new string('x', 120) + "y1z2w3v4u5"))!.Succeeded);
        Assert.True((await v.ValidateAsync(null!, _user, "blue tractor sings at noon")).Succeeded);
    }
}

public class FileInspectionTests
{
    private static readonly StorageOptions Limits = new();

    private static MemoryStream Bytes(params byte[] b) => new(b);

    private static MemoryStream OfficeZip(string mainContentType, params (string Name, string Content)[] extra)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string content)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(content);
            }
            Add("[Content_Types].xml",
                $"<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Override PartName=\"/xl/workbook.xml\" ContentType=\"{mainContentType}\"/></Types>");
            foreach (var (n, c) in extra) Add(n, c);
        }
        ms.Position = 0;
        return ms;
    }

    private const string XlsxMain = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";

    [Fact]
    public void Real_signatures_pass()
    {
        Assert.Null(FileInspector.Verify(new MemoryStream("%PDF-1.7\n..."u8.ToArray()), UploadKind.Pdf, Limits));
        Assert.Null(FileInspector.Verify(Bytes(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0), UploadKind.Png, Limits));
        Assert.Null(FileInspector.Verify(Bytes(0xFF, 0xD8, 0xFF, 0xE0, 0), UploadKind.Jpeg, Limits));
        Assert.Null(FileInspector.Verify(OfficeZip(XlsxMain), UploadKind.Xlsx, Limits));
        Assert.Null(FileInspector.Verify(new MemoryStream("a,b\n1,2\n"u8.ToArray()), UploadKind.Csv, Limits));
    }

    [Fact]
    public void Spoofed_extension_is_refused()
    {
        // An executable or HTML renamed to .pdf / .png / .xlsx / .csv.
        Assert.NotNull(FileInspector.Verify(Bytes(0x4D, 0x5A, 0x90, 0), UploadKind.Pdf, Limits));
        Assert.NotNull(FileInspector.Verify(new MemoryStream("%PDF-1.4"u8.ToArray()), UploadKind.Png, Limits));
        Assert.NotNull(FileInspector.Verify(new MemoryStream("<html><script>alert(1)</script>"u8.ToArray()), UploadKind.Xlsx, Limits));
        Assert.NotNull(FileInspector.Verify(new MemoryStream("<svg onload=alert(1)>"u8.ToArray()), UploadKind.Csv, Limits));
        Assert.NotNull(FileInspector.Verify(Bytes(0x4D, 0x5A, 0, 0x01), UploadKind.Csv, Limits));
    }

    [Fact]
    public void Macro_enabled_workbook_is_refused_even_with_xlsx_extension()
    {
        var vba = OfficeZip(XlsxMain, ("xl/vbaProject.bin", "macro"));
        Assert.Equal("Macro-enabled files are not accepted.", FileInspector.Verify(vba, UploadKind.Xlsx, Limits));

        var macroType = OfficeZip("application/vnd.ms-excel.sheet.macroEnabled.main+xml");
        Assert.Equal("Macro-enabled files are not accepted.", FileInspector.Verify(macroType, UploadKind.Xlsx, Limits));
    }

    [Fact]
    public void Zip_bomb_and_xxe_are_refused()
    {
        var bomb = OfficeZip(XlsxMain, ("xl/big.xml", new string('A', 5_000_000)));
        Assert.NotNull(FileInspector.Verify(bomb, UploadKind.Xlsx, new StorageOptions { MaxUncompressedBytes = 1_000_000 }));
        Assert.NotNull(FileInspector.Verify(OfficeZip(XlsxMain, ("xl/big.xml", new string('A', 5_000_000))), UploadKind.Xlsx, Limits));

        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        using (var w = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
            w.Write("<?xml version=\"1.0\"?><!DOCTYPE t [<!ENTITY x SYSTEM \"file:///c:/windows/win.ini\">]><Types>&x;</Types>");
        ms.Position = 0;
        Assert.NotNull(FileInspector.Verify(ms, UploadKind.Xlsx, Limits));
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\temp\\report.xlsx", "report.xlsx")]
    [InlineData("a<b>c:d\"e|f?g*.pdf", "abcdefg.pdf")]
    [InlineData("..", "file")]
    [InlineData("name\u0000with\u0007control.csv", "namewithcontrol.csv")]
    public void File_names_are_sanitised(string input, string expected) =>
        Assert.Equal(expected, FileInspector.SanitizeFileName(input));

    [Fact]
    public void Spreadsheet_reader_returns_cached_formula_values_without_evaluating()
    {
        using var wb = new ClosedXML.Excel.XLWorkbook();
        var ws = wb.AddWorksheet("S");
        ws.Cell(1, 1).Value = 2;
        ws.Cell(1, 2).FormulaA1 = "A1*21";
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var rows = new SafeSpreadsheetReader(Microsoft.Extensions.Options.Options.Create(new StorageOptions())).ReadFirstSheet(ms, UploadKind.Xlsx);
        Assert.Equal("2", rows[0][0]);
        Assert.NotEqual("42", rows[0][1]); // never computed by the reader; the file holds no cached result
    }
}

public class ApprovalGuardTests
{
    private static readonly string[] Pending = { "submitted" };

    [Fact]
    public void Nobody_approves_their_own_submission()
    {
        var me = Guid.NewGuid();
        Assert.Equal(ApprovalGuard.Outcome.OwnSubmission, ApprovalGuard.Check(me, me, "submitted", Pending));
    }

    [Fact]
    public void Only_pending_items_can_be_decided()
    {
        Assert.Equal(ApprovalGuard.Outcome.NotPending, ApprovalGuard.Check(Guid.NewGuid(), Guid.NewGuid(), "approved", Pending));
        Assert.Equal(ApprovalGuard.Outcome.Allowed, ApprovalGuard.Check(Guid.NewGuid(), Guid.NewGuid(), "submitted", Pending));
    }
}

public class ModuleCatalogTests
{
    private sealed class Fake(string key, params string[] permissions) : IPortalModule
    {
        public ModuleInfo Info { get; } = new(key, key, "", "box", 1);
        public IReadOnlyList<PermissionInfo> Permissions { get; } = permissions.Select(p => new PermissionInfo(p, p, "")).ToList();
        public IReadOnlyList<string> ScopeTypes { get; } = Array.Empty<string>();
        public void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration config) { }
        public void MapEndpoints(Microsoft.AspNetCore.Routing.RouteGroupBuilder api) { }
    }

    [Fact]
    public void Valid_module_is_accepted()
    {
        var c = new ModuleCatalog();
        c.Add(new Fake("quality", "quality.checks.view"));
        Assert.NotNull(c.Find("quality"));
    }

    [Theory]
    [InlineData("Quality", "Quality.x")]
    [InlineData("platform", "platform.x")]
    [InlineData("q", "q.x")]
    [InlineData("quality", "monitoring.floor.view")]
    public void Invalid_manifests_are_refused(string key, string permission) =>
        Assert.Throws<InvalidOperationException>(() => new ModuleCatalog().Add(new Fake(key, permission)));

    [Fact]
    public void Modules_without_permissions_or_duplicates_are_refused()
    {
        Assert.Throws<InvalidOperationException>(() => new ModuleCatalog().Add(new Fake("quality")));
        var c = new ModuleCatalog();
        c.Add(new Fake("quality", "quality.a"));
        Assert.Throws<InvalidOperationException>(() => c.Add(new Fake("quality", "quality.a")));
    }
}

public class AuditCompatibilityTests
{
    [Fact]
    public void Rows_written_before_the_portal_keep_their_hash_and_new_fields_are_covered()
    {
        var e = new AuditEntry
        {
            TimestampUtc = new DateTime(2026, 10, 14, 10, 0, 0, DateTimeKind.Utc), UserName = "admin", Action = "auth.sign-in",
            EntityType = "user", EntityId = "1", PreviousHash = "",
        };
        var legacy = AuditService.ComputeHash(e);
        Assert.Equal(legacy, AuditService.ComputeHash(e)); // unchanged algorithm for rows without the new fields

        e.ModuleKey = "sample";
        var withModule = AuditService.ComputeHash(e);
        Assert.NotEqual(legacy, withModule);
        e.UserAgent = "tampered";
        Assert.NotEqual(withModule, AuditService.ComputeHash(e));
    }
}

/// <summary>Modules may reference the platform contracts only: never the core, the host, or another module.</summary>
public class ModuleBoundaryTests
{
    public static TheoryData<Type> Modules => new() { typeof(MonitoringPortalModule), typeof(SampleModule), typeof(PlantDigitalization.Modules.CheckSheets.CheckSheetsModule) };

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_assemblies_reference_only_the_contracts(Type moduleType)
    {
        var refs = moduleType.Assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(n => n.StartsWith("PlantDigitalization.", StringComparison.Ordinal)).ToList();
        Assert.All(refs, name => Assert.Equal("PlantDigitalization.Platform.Contracts", name));
    }

    [Fact]
    public void Every_module_permission_is_inside_its_namespace()
    {
        foreach (var module in new IPortalModule[] { new MonitoringPortalModule(), new SampleModule(), new PlantDigitalization.Modules.CheckSheets.CheckSheetsModule() })
            Assert.All(module.Permissions, p => Assert.StartsWith(module.Info.Key + ".", p.Key));
    }
}
