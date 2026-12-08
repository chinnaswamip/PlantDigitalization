using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PlantDigitalization.Api.Startup;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.Sample;
using CsP = PlantDigitalization.Modules.CheckSheets.CheckSheetPermissions;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Organisation;
using PlantDigitalization.Platform.Portal;

// CREATE/DROP DATABASE take an identifier; the name is generated here from a GUID, never from input.
#pragma warning disable CA2100

namespace PlantDigitalization.Tests.Api;

/// <summary>
/// Runs the real API against a fresh PostgreSQL database created for the test run and dropped afterwards.
/// Set PD_TEST_PG to a server connection string whose login may create databases, e.g.
/// <c>Host=127.0.0.1;Username=postgres;Password=...</c>. Without it the API tests are skipped.
/// </summary>
public sealed class PortalApiFixture : IAsyncLifetime
{
    public const string Password = "Test passphrase for the portal 1";

    private readonly string? _server = Environment.GetEnvironmentVariable("PD_TEST_PG");
    private readonly string _database = "pd_test_" + Guid.NewGuid().ToString("N")[..12];
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "pd-tests-" + Guid.NewGuid().ToString("N")[..8]);
    private WebApplicationFactory<Program>? _factory;

    public bool Available => _server is not null;

    /// <summary>Stands in for the SMTP server: records what would be sent, and can be told to fail.</summary>
    public FakeEmailTransport Mail { get; } = new();
    public WebApplicationFactory<Program> Factory => _factory ?? throw new InvalidOperationException("Not started.");
    public IServiceProvider Services => Factory.Services;

    public Guid PlantA { get; private set; }
    public Guid PlantB { get; private set; }
    public Guid LineA1 { get; private set; }
    public Guid LineA2 { get; private set; }
    public Guid MachineA1 { get; private set; }
    public Guid MachineA2 { get; private set; }

    public void RequireDb() => Assert.SkipWhen(!Available, "Set PD_TEST_PG to run the API tests against PostgreSQL.");

    public async ValueTask InitializeAsync()
    {
        if (!Available) return;
        await using (var admin = new NpgsqlConnection(_server))
        {
            await admin.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE {_database}", admin);
            await cmd.ExecuteNonQueryAsync();
        }

        var cs = new NpgsqlConnectionStringBuilder(_server) { Database = _database }.ConnectionString;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            foreach (var (k, v) in new Dictionary<string, string>
            {
                ["ConnectionStrings:PlantDigitalization"] = cs,
                ["Database:MigrateOnStartup"] = "true",
                ["Portal:SampleModule"] = "true",
                ["Ingestion:RunInApi"] = "false",
                ["Mqtt:Host"] = "",
                ["DataProtection:KeysPath"] = Path.Combine(_temp, "keys"),
                ["Logging:Path"] = Path.Combine(_temp, "logs"),
                ["Storage:Root"] = Path.Combine(_temp, "files"),
                ["RateLimits:LoginPerMinute"] = "10000",
                ["RateLimits:SensitivePerMinute"] = "10000",
                ["RateLimits:ApiPerMinute"] = "100000",
                ["Bootstrap:SuperAdmin:UserName"] = "",
                ["Serilog:MinimumLevel:Default"] = "Warning",
                ["Email:Mode"] = "Disabled",
                ["Email:PortalBaseUrl"] = "https://portal.example.test/",
                ["Email:FromAddress"] = "portal@example.test",
                ["CheckSheets:RunReminders"] = "false",
            })
                b.UseSetting(k, v);
            b.ConfigureTestServices(s => s.AddSingleton<PlantDigitalization.Platform.Email.IEmailTransport>(Mail));
        });
        _ = Factory.Server; // start: migrations and registry sync run here
        await SeedAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();
        if (!Available) return;
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(_server);
        await admin.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS {_database} WITH (FORCE)", admin);
        await cmd.ExecuteNonQueryAsync();
        try { Directory.Delete(_temp, recursive: true); } catch (IOException) { }
    }

    // ------------------------------------------------------------------ seed

    /// <summary>Test users by name. Each covers one access situation.</summary>
    public static class U
    {
        public const string Admin = "t.admin";                 // Super Admin
        public const string MonitorOnly = "t.monitor";         // Supervisor in plant A: one module
        public const string Multi = "t.multi";                 // Supervisor + requester in A: two modules
        public const string NoModule = "t.none";               // no roles
        public const string RequesterA = "t.req.a";            // requester in A
        public const string RequesterA2 = "t.req.a2";          // another requester in A
        public const string RequesterB = "t.req.b";            // requester in B only
        public const string ApproverA = "t.appr.a";            // approver in A
        public const string ApproverSelf = "t.appr.self";      // requester and approver in A
        public const string OwnOnly = "t.own";                 // requester + viewer in A, scope "own"
        public const string Operator = "t.operator";           // operator in A, scope: machine A2 only
        public const string PlantAdminA = "t.padmin";          // plant admin in A
        public const string Lockout = "t.lockout";
        public const string Victim = "t.victim";               // for deactivation / password tests
        public const string Checks = "t.checks";               // check sheets filler in A: one module
        public const string CsOperator = "t.cs.op";            // check sheets operator in A, A-shift, approver t.cs.mgr
        public const string CsOperator2 = "t.cs.op2";          // operator mapped to the cooling-fan sheet only
        public const string CsManager = "t.cs.mgr";            // approves t.cs.op's sheets
        public const string CsManager2 = "t.cs.mgr2";          // another manager: not t.cs.op's approver
        public const string CsAdmin = "t.cs.admin";            // check-sheet admin: all teams
    }

    public Guid UserId(string userName)
    {
        using var scope = Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Users.Where(u => u.UserName == userName).Select(u => u.Id).Single();
    }

    private async Task SeedAsync()
    {
        using var scope = Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<PlatformDbContext>();
        var users = sp.GetRequiredService<UserManager<AppUser>>();
        var now = DateTime.UtcNow;

        var a = new Plant { Code = "PA", Name = "Plant A", TimeZone = "Asia/Kolkata", CreatedUtc = now };
        var b = new Plant { Code = "PB", Name = "Plant B", TimeZone = "Asia/Kolkata", CreatedUtc = now };
        var section = new Section { PlantId = a.Id, Name = "Assembly" };
        var l1 = new Line { SectionId = section.Id, Code = "L1", Name = "Line 1" };
        var l2 = new Line { SectionId = section.Id, Code = "L2", Name = "Line 2" };
        section.Lines.AddRange(new[] { l1, l2 });
        a.Sections.Add(section);
        db.Plants.AddRange(a, b);
        await db.SaveChangesAsync();
        (PlantA, PlantB, LineA1, LineA2) = (a.Id, b.Id, l1.Id, l2.Id);

        var mdb = sp.GetRequiredService<MonitoringDbContext>();
        var m1 = new Machine { PlantId = a.Id, MachineNumber = 1, DisplayName = "M-01", HeartbeatTopic = "t/m1/hb" };
        var m2 = new Machine { PlantId = a.Id, MachineNumber = 2, DisplayName = "M-02", HeartbeatTopic = "t/m2/hb" };
        foreach (var m in new[] { m1, m2 })
            for (var i = 0; i < 3; i++)
                m.Lamps.Add(new MachineLamp
                {
                    MachineId = m.Id, Position = i + 1, Topic = $"t/{m.MachineNumber}/{i}",
                    Color = new[] { LampColors.Red, LampColors.Yellow, LampColors.Green }[i],
                    Signal = new[] { LampSignals.Stopped, LampSignals.Warning, LampSignals.Running }[i],
                });
        mdb.Machines.AddRange(m1, m2);
        await mdb.SaveChangesAsync();
        (MachineA1, MachineA2) = (m1.Id, m2.Id);

        var requester = await DevSeed.EnsureRoleAsync(db, DevSeed.RequesterRole, "Sample requester", new[] { SampleModule.P.View, SampleModule.P.Create }, now);
        var approver = await DevSeed.EnsureRoleAsync(db, DevSeed.ApproverRole, "Sample approver", new[] { SampleModule.P.View, SampleModule.P.Approve }, now);

        async Task<Guid> User(string name, params (Guid Role, Guid? Plant)[] roles)
        {
            var u = new AppUser { UserName = name, DisplayName = name, CreatedUtc = now, PasswordChangedUtc = now, Email = name.StartsWith("t.cs.") ? name + "@example.test" : null };
            var r = await users.CreateAsync(u, Password);
            Assert.True(r.Succeeded, string.Join("; ", r.Errors.Select(e => e.Description)));
            foreach (var (role, plant) in roles) db.PortalUserRoles.Add(new UserRole { UserId = u.Id, RoleId = role, PlantId = plant, CreatedUtc = now });
            await db.SaveChangesAsync();
            return u.Id;
        }

        await User(U.Admin, (Roles.SuperAdminId, null));
        await User(U.MonitorOnly, (Roles.SupervisorId, a.Id));
        await User(U.Multi, (Roles.SupervisorId, a.Id), (requester.Id, a.Id));
        await User(U.NoModule);
        await User(U.RequesterA, (requester.Id, a.Id));
        await User(U.RequesterA2, (requester.Id, a.Id));
        await User(U.RequesterB, (requester.Id, b.Id));
        await User(U.ApproverA, (approver.Id, a.Id));
        await User(U.ApproverSelf, (requester.Id, a.Id), (approver.Id, a.Id));
        var own = await User(U.OwnOnly, (requester.Id, a.Id));
        db.UserDataScopes.Add(new UserDataScope { UserId = own, ModuleKey = SampleModule.Key, ScopeType = "own", CreatedUtc = now });
        var op = await User(U.Operator, (Roles.OperatorId, a.Id));
        db.UserDataScopes.Add(new UserDataScope { UserId = op, ModuleKey = "monitoring", ScopeType = "machine", ScopeValue = m2.Id.ToString(), CreatedUtc = now });
        await User(U.PlantAdminA, (Roles.PlantAdminId, a.Id));
        await User(U.Lockout, (Roles.SupervisorId, a.Id));
        await User(U.Victim, (Roles.SupervisorId, a.Id));
        var checks = await DevSeed.EnsureRoleAsync(db, DevSeed.CheckSheetsRole, "Check sheet filler",
            new[] { PlantDigitalization.Modules.CheckSheets.CheckSheetPermissions.View, PlantDigitalization.Modules.CheckSheets.CheckSheetPermissions.Fill }, now);
        await User(U.Checks, (checks.Id, a.Id));

        // Check Sheets: standard masters for plant A, three roles, and profiles that link the operator to their manager.
        var cs = sp.GetRequiredService<PlantDigitalization.Modules.CheckSheets.Data.CheckSheetsDbContext>();
        await PlantDigitalization.Modules.CheckSheets.Data.MasterData.SeedPlantAsync(cs, a.Id, CancellationToken.None);
        var mgrRole = await DevSeed.EnsureRoleAsync(db, DevSeed.CheckSheetsManagerRole, "Check sheet manager",
            new[] { CsP.View, CsP.Approve, CsP.Export }, now);
        var admRole = await DevSeed.EnsureRoleAsync(db, DevSeed.CheckSheetsAdminRole, "Check sheet admin", CsP.All.Select(p => p.Key).ToArray(), now);
        var opId = await User(U.CsOperator, (checks.Id, a.Id));
        var op2Id = await User(U.CsOperator2, (checks.Id, a.Id));
        var mgrId = await User(U.CsManager, (mgrRole.Id, a.Id));
        await User(U.CsManager2, (mgrRole.Id, a.Id));
        await User(U.CsAdmin, (admRole.Id, a.Id));
        var dept = await cs.Departments.FirstAsync(d => d.PlantId == a.Id);
        var fan = await cs.Templates.FirstAsync(t => t.Key == "ivaf36");
        cs.UserProfiles.Add(new PlantDigitalization.Modules.CheckSheets.Domain.UserProfile
        { UserId = opId, PlantId = a.Id, EmployeeId = "24194", Designation = "Permanent Operator", DepartmentId = dept.Id, ShiftCode = "A", EngineerName = "Naveen Kumar", ApproverUserId = mgrId, AllSheets = true });
        var p2 = new PlantDigitalization.Modules.CheckSheets.Domain.UserProfile
        { UserId = op2Id, PlantId = a.Id, EmployeeId = "24195", Designation = "Permanent Operator", DepartmentId = dept.Id, ShiftCode = "A", ApproverUserId = mgrId };
        p2.Templates.Add(new PlantDigitalization.Modules.CheckSheets.Domain.UserTemplate { UserId = op2Id, TemplateId = fan.Id });
        cs.UserProfiles.Add(p2);
        await cs.SaveChangesAsync();
        await db.SaveChangesAsync();
        AccessService.InvalidateAll();
    }

    // ------------------------------------------------------------------ clients

    public ApiClient Anonymous() => new(Factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = true,
    }));

    public async Task<ApiClient> SignInAsync(string userName, string? password = null)
    {
        var c = Anonymous();
        var res = await c.LoginAsync(userName, password ?? Password);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return c;
    }
}

/// <summary>An HTTP client that carries the session cookie and the anti-forgery header, like the web app does.</summary>
public sealed class ApiClient(HttpClient http) : IDisposable
{
    public HttpClient Http { get; } = http;
    private string? _xsrf;

    public async Task RefreshAntiforgeryAsync(bool forSignIn = false)
    {
        var res = await Http.GetAsync(forSignIn ? "/api/auth/antiforgery?purpose=sign-in" : "/api/auth/antiforgery");
        var cookie = res.Headers.TryGetValues("Set-Cookie", out var values) ? values.FirstOrDefault(v => v.StartsWith("XSRF-TOKEN=")) : null;
        _xsrf = cookie is null ? null : Uri.UnescapeDataString(cookie.Split(';')[0]["XSRF-TOKEN=".Length..]);
        Http.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        if (_xsrf is not null) Http.DefaultRequestHeaders.Add("X-XSRF-TOKEN", _xsrf);
    }

    public async Task<HttpResponseMessage> LoginAsync(string userName, string password, string? returnUrl = null)
    {
        await RefreshAntiforgeryAsync(forSignIn: true);
        var res = await Http.PostAsJsonAsync("/api/auth/login", new { userName, password, returnUrl });
        await RefreshAntiforgeryAsync();
        return res;
    }

    public Task<HttpResponseMessage> GetAsync(string url) => Http.GetAsync(url);
    public Task<HttpResponseMessage> PostAsync(string url, object? body = null) => Http.PostAsJsonAsync(url, body ?? new { });
    public Task<HttpResponseMessage> PutAsync(string url, object body) => Http.PutAsJsonAsync(url, body);
    public Task<HttpResponseMessage> DeleteAsync(string url) => Http.DeleteAsync(url);

    public async Task<T> GetJsonAsync<T>(string url)
    {
        var res = await Http.GetAsync(url);
        Assert.True(res.IsSuccessStatusCode, $"GET {url} → {(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        return (await res.Content.ReadFromJsonAsync<T>())!;
    }

    public void Dispose() => Http.Dispose();
}

[CollectionDefinition(Name)]
public sealed class PortalApiCollection : ICollectionFixture<PortalApiFixture>
{
    public const string Name = "portal-api";
}

public sealed class FakeEmailTransport : PlantDigitalization.Platform.Email.IEmailTransport
{
    public System.Collections.Concurrent.ConcurrentQueue<MimeKit.MimeMessage> Sent { get; } = new();
    /// <summary>Messages whose subject contains this text fail.</summary>
    public string? FailSubjectContaining { get; set; }

    public Task SendAsync(MimeKit.MimeMessage message, CancellationToken ct)
    {
        if (FailSubjectContaining is { } f && message.Subject.Contains(f, StringComparison.Ordinal)) throw new InvalidOperationException("SMTP down (test)");
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}
