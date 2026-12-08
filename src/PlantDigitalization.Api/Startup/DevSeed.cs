using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.Sample;
using CS = PlantDigitalization.Modules.CheckSheets.CheckSheetPermissions;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Organisation;
using PlantDigitalization.Platform.Portal;

namespace PlantDigitalization.Api.Startup;

/// <summary>
/// Development and test users that cover the launcher cases. Runs only in Development with Seed:TestUsers=true;
/// the password comes from configuration (user secrets), never from code.
/// <list type="bullet">
/// <item><c>dev.admin</c>: Super Admin (every module and Administration).</item>
/// <item><c>single.module</c>: Supervisor in the DEV plant, so Machine Monitoring only; lands straight in it.</item>
/// <item><c>multi.module</c>: Supervisor plus Sample requester, so two modules; lands on Home.</item>
/// <item><c>checks.user</c> (operator, A-shift), <c>checks.manager</c> (approves), <c>checks.admin</c>: Check Sheets only.</item>
/// <item><c>no.module</c>: no roles; sees "No modules assigned".</item>
/// </list>
/// </summary>
public static class DevSeed
{
    public const string PlantCode = "DEV";
    public const string RequesterRole = "sample-requester";
    public const string ApproverRole = "sample-approver";
    public const string CheckSheetsRole = "checksheets-filler";

    public static async Task SeedAsync(IServiceProvider sp, string? password, ILogger log, string? plantName = null)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            log.LogWarning("Seed:TestUsers is on but Seed:Password is not set; no test users created.");
            return;
        }

        var db = sp.GetRequiredService<PlatformDbContext>();
        var users = sp.GetRequiredService<UserManager<AppUser>>();
        var now = DateTime.UtcNow;

        var plant = await db.Plants.Include(p => p.Sections).ThenInclude(s => s.Lines).FirstOrDefaultAsync(p => p.Code == PlantCode);
        if (plant is null)
        {
            plant = new Plant { Code = PlantCode, Name = string.IsNullOrWhiteSpace(plantName) ? "Development Plant" : plantName.Trim(), TimeZone = "Asia/Kolkata", CreatedUtc = now };
            var section = new Section { PlantId = plant.Id, Name = "Assembly", SortOrder = 1 };
            section.Lines.Add(new Line { SectionId = section.Id, Code = "L1", Name = "Line 1", SortOrder = 1 });
            section.Lines.Add(new Line { SectionId = section.Id, Code = "L2", Name = "Line 2", SortOrder = 2 });
            plant.Sections.Add(section);
            db.Plants.Add(plant);
            await db.SaveChangesAsync();
        }

        var sampleRegistered = sp.GetRequiredService<ModuleCatalog>().Find(SampleModule.Key) is not null;
        if (sampleRegistered)
        {
            await EnsureRoleAsync(db, RequesterRole, "Sample requester", new[] { SampleModule.P.View, SampleModule.P.Create }, now);
            await EnsureRoleAsync(db, ApproverRole, "Sample approver", new[] { SampleModule.P.View, SampleModule.P.Approve }, now);
        }

        async Task UserAsync(string userName, string displayName, params (Guid RoleId, bool Global)[] roles)
        {
            if (await users.FindByNameAsync(userName) is not null) return;
            var user = new AppUser { UserName = userName, DisplayName = displayName, CreatedUtc = now, PasswordChangedUtc = now, EmailConfirmed = true };
            var result = await users.CreateAsync(user, password);
            if (!result.Succeeded) { log.LogError("Seed user {User}: {Errors}", userName, string.Join("; ", result.Errors.Select(e => e.Description))); return; }
            foreach (var (roleId, global) in roles)
                db.PortalUserRoles.Add(new UserRole { UserId = user.Id, RoleId = roleId, PlantId = global ? null : plant.Id, CreatedUtc = now });
            await db.SaveChangesAsync();
            log.LogInformation("Seeded test user {User}", userName);
        }

        await UserAsync("dev.admin", "Dev Administrator", (Roles.SuperAdminId, true));
        await UserAsync("single.module", "Single Module User", (Roles.SupervisorId, false));
        if (sampleRegistered)
        {
            var requester = await db.PortalRoles.Where(r => r.Key == RequesterRole).Select(r => r.Id).FirstAsync();
            await UserAsync("multi.module", "Multi Module User", (Roles.SupervisorId, false), (requester, false));
        }
        // Check Sheets: operator fills, manager approves the team's sheets, admin runs dashboard, analytics and settings.
        var op = await EnsureRoleAsync(db, CheckSheetsRole, "Check sheet operator", new[] { CS.View, CS.Fill }, now);
        var mgr = await EnsureRoleAsync(db, CheckSheetsManagerRole, "Check sheet manager", new[] { CS.View, CS.Approve, CS.Export }, now);
        var adm = await EnsureRoleAsync(db, CheckSheetsAdminRole, "Check sheet admin", CS.All.Select(p => p.Key).ToArray(), now);
        await UserAsync("checks.user", "Rohit Sharma", (op.Id, false));
        await UserAsync("checks.manager", "Prakash Rao", (mgr.Id, false));
        await UserAsync("checks.admin", "Check Sheet Admin", (adm.Id, false));
        // development: every Check Sheets test user receives its emails in the shared test mailbox
        const string testMailbox = "contact@traciumtech.com";
        foreach (var n in new[] { "checks.user", "checks.manager", "checks.admin" })
            if (await users.FindByNameAsync(n) is { } u && (u.Email is null || u.Email.EndsWith("@example.test", StringComparison.OrdinalIgnoreCase)))
            { u.Email = testMailbox; await users.UpdateAsync(u); }
        await UserAsync("no.module", "No Module User");
        await CheckSheetProfilesAsync(sp, plant.Id, users, log);
        AccessService.InvalidateAll();
    }

    public const string CheckSheetsManagerRole = "checksheets-manager";
    public const string CheckSheetsAdminRole = "checksheets-admin";

    /// <summary>The DEV plant gets the standard check-sheet masters, and the test users realistic profiles.</summary>
    private static async Task CheckSheetProfilesAsync(IServiceProvider sp, Guid plantId, UserManager<AppUser> users, ILogger log)
    {
        var db = sp.GetRequiredService<PlantDigitalization.Modules.CheckSheets.Data.CheckSheetsDbContext>();
        await PlantDigitalization.Modules.CheckSheets.Data.MasterData.SeedPlantAsync(db, plantId, CancellationToken.None);
        var dept = await db.Departments.FirstAsync(d => d.PlantId == plantId);
        var manager = await users.FindByNameAsync("checks.manager");
        if (manager is not null && dept.HeadUserId is null) dept.HeadUserId = manager.Id;

        async Task ProfileAsync(string userName, string emp, string designation, string? shift, string? engineer)
        {
            if (await users.FindByNameAsync(userName) is not { } u || await db.UserProfiles.AnyAsync(p => p.UserId == u.Id)) return;
            db.UserProfiles.Add(new PlantDigitalization.Modules.CheckSheets.Domain.UserProfile
            {
                UserId = u.Id, PlantId = plantId, EmployeeId = emp, Designation = designation, DepartmentId = dept.Id, ShiftCode = shift,
                EngineerName = engineer, ApproverUserId = userName == "checks.user" ? manager?.Id : null, AllSheets = true, UpdatedUtc = DateTime.UtcNow,
            });
        }
        await ProfileAsync("checks.user", "24194", "Permanent Operator", "A", "Naveen Kumar");
        await ProfileAsync("checks.manager", "M0001", "Section Manager", null, null);
        await ProfileAsync("checks.admin", "A0001", "Plant Manager", null, null);
        await db.SaveChangesAsync();
        log.LogInformation("Check-sheet masters and test profiles ready for the DEV plant");
    }

    public static async Task<Role> EnsureRoleAsync(PlatformDbContext db, string key, string name, string[] permissions, DateTime now)
    {
        var role = await db.PortalRoles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Key == key);
        if (role is not null)
        {
            // development only: a seeded role picks up permissions added to its module since it was created
            var missing = permissions.Where(p => role.Permissions.All(x => x.PermissionKey != p)).ToList();
            if (missing.Count > 0)
            {
                role.Permissions.AddRange(missing.Select(p => new RolePermission { RoleId = role.Id, PermissionKey = p }));
                role.UpdatedUtc = now;
                await db.SaveChangesAsync();
            }
            return role;
        }
        role = new Role { Key = key, Name = name, Description = "Created by the development seed.", CreatedUtc = now, UpdatedUtc = now };
        role.Permissions.AddRange(permissions.Select(p => new RolePermission { RoleId = role.Id, PermissionKey = p }));
        db.PortalRoles.Add(role);
        await db.SaveChangesAsync();
        return role;
    }
}
