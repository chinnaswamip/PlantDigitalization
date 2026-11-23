using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Layouts;
using PlantDigitalization.Modules.MachineMonitoring.Machines;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Organisation;
using PlantDigitalization.Platform.Security;

namespace PlantDigitalization.Api.Endpoints;

public sealed record RoleAssignmentInput(string RoleKey, Guid? PlantId);
public sealed record UserInput(
    string UserName, string? Email, string DisplayName, bool IsActive, string? Password, string? PreferredLanguage,
    IReadOnlyList<RoleAssignmentInput> Roles, IReadOnlyList<Guid>? MachineIds);
public sealed record ResetPasswordInput(string NewPassword);
public sealed record PlantInput(string Code, string Name, string TimeZone, bool IsActive);
public sealed record SectionInput(string Name, int SortOrder);
public sealed record LineInput(Guid SectionId, string Code, string Name, int SortOrder);

public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/admin");

        g.MapGet("/roles", () => Results.Ok(Roles.Definitions.Select(r => new { r.Key, r.Name, r.Description, r.GlobalScope, r.SeesAllMachinesInScope, Permissions = r.Permissions.OrderBy(p => p) })))
            .RequirePermission(Permissions.UsersManage);

        MapUsers(g);
        MapMachines(g);
        MapLayouts(g);
        MapOrganisation(g);
        MapAudit(g);
    }

    // ------------------------------------------------------------------ users

    private static void MapUsers(RouteGroupBuilder g)
    {
        g.MapGet("/users", async (Guid? plantId, HttpContext http, PlatformDbContext db, MonitoringDbContext mdb) =>
        {
            var profile = await http.ProfileAsync();
            var scope = profile.PlantsWith(Permissions.UsersManage).ToHashSet();
            if (plantId is { } p && !scope.Contains(p)) return Results.Forbid();

            var assignments = await db.RoleAssignments.AsNoTracking().ToListAsync();
            var users = await db.Users.AsNoTracking().OrderBy(u => u.UserName).ToListAsync();
            var machineAssignments = await mdb.MachineAssignments.AsNoTracking().ToListAsync();

            var visible = users.Where(u =>
            {
                var mine = assignments.Where(a => a.UserId == u.Id).ToList();
                if (profile.IsSuperAdmin) return plantId is null || mine.Any(a => a.PlantId == plantId);
                // Plant admins see users who hold roles in their plants, plus users with no roles yet.
                if (mine.Any(a => a.RoleKey == Roles.SuperAdmin)) return false;
                return mine.Count == 0 ? plantId is null : mine.Any(a => a.PlantId is { } ap && scope.Contains(ap) && (plantId is null || ap == plantId));
            });

            return Results.Ok(visible.Select(u => new
            {
                u.Id, u.UserName, u.Email, u.DisplayName, u.IsActive, u.PreferredLanguage, u.LastSignInUtc, u.CreatedUtc,
                LockedOut = u.LockoutEnd is { } le && le > DateTimeOffset.UtcNow,
                u.MustChangePassword,
                Roles = assignments.Where(a => a.UserId == u.Id).Select(a => new { a.RoleKey, a.PlantId }),
                MachineIds = machineAssignments.Where(a => a.UserId == u.Id).Select(a => a.MachineId),
            }));
        }).RequirePermission(Permissions.UsersManage);

        g.MapPost("/users", (UserInput input, HttpContext http, UserManager<AppUser> users, PlatformDbContext db,
            MonitoringDbContext mdb, AccessService access, AuditService audit, TimeProvider clock) =>
            SaveUserAsync(null, input, http, users, db, mdb, access, audit, clock)).RequirePermission(Permissions.UsersManage);

        g.MapPut("/users/{id:guid}", (Guid id, UserInput input, HttpContext http, UserManager<AppUser> users, PlatformDbContext db,
            MonitoringDbContext mdb, AccessService access, AuditService audit, TimeProvider clock) =>
            SaveUserAsync(id, input, http, users, db, mdb, access, audit, clock)).RequirePermission(Permissions.UsersManage);

        g.MapPost("/users/{id:guid}/reset-password", async (Guid id, ResetPasswordInput input, HttpContext http,
            UserManager<AppUser> users, PlatformDbContext db, AuditService audit) =>
        {
            var profile = await http.ProfileAsync();
            if (await users.FindByIdAsync(id.ToString()) is not { } user) return Results.NotFound();
            if (!await CanManageAsync(profile, id, db)) return Results.Forbid();

            var token = await users.GeneratePasswordResetTokenAsync(user);
            var result = await users.ResetPasswordAsync(user, token, input.NewPassword ?? "");
            if (!result.Succeeded) return Results.ValidationProblem(new Dictionary<string, string[]> { ["newPassword"] = result.Errors.Select(e => e.Description).ToArray() });

            user.MustChangePassword = true;
            await users.SetLockoutEndDateAsync(user, null);
            await users.ResetAccessFailedCountAsync(user);
            await users.UpdateSecurityStampAsync(user);
            await users.UpdateAsync(user);
            await audit.WriteAsync(http.Audit(), AuditActions.UserPasswordReset, "user", id.ToString());
            return Results.NoContent();
        }).RequirePermission(Permissions.UsersManage);
    }

    /// <summary>A plant admin may manage a user only when every role the user holds is inside the admin's plants.</summary>
    private static async Task<bool> CanManageAsync(AccessProfile profile, Guid userId, PlatformDbContext db)
    {
        if (profile.IsSuperAdmin) return true;
        var scope = profile.PlantsWith(Permissions.UsersManage).ToHashSet();
        var theirs = await db.RoleAssignments.AsNoTracking().Where(a => a.UserId == userId).ToListAsync();
        return theirs.All(a => a.RoleKey != Roles.SuperAdmin && a.PlantId is { } p && scope.Contains(p));
    }

    private static async Task<IResult> SaveUserAsync(Guid? id, UserInput input, HttpContext http, UserManager<AppUser> users,
        PlatformDbContext db, MonitoringDbContext mdb, AccessService access, AuditService audit, TimeProvider clock)
    {
        var profile = await http.ProfileAsync();
        var scope = profile.PlantsWith(Permissions.UsersManage).ToHashSet();
        var errors = new Dictionary<string, string[]>();

        var userName = input.UserName?.Trim() ?? "";
        if (userName.Length is < 3 or > 100) errors["userName"] = new[] { "Enter a user name of 3 to 100 characters." };
        if (string.IsNullOrWhiteSpace(input.DisplayName)) errors["displayName"] = new[] { "Enter the person's name." };

        var roles = (input.Roles ?? Array.Empty<RoleAssignmentInput>()).DistinctBy(r => (r.RoleKey, r.PlantId)).ToList();
        foreach (var r in roles)
        {
            var def = Roles.Find(r.RoleKey);
            if (def is null) { errors["roles"] = new[] { $"Unknown role '{r.RoleKey}'." }; continue; }
            if (def.GlobalScope && !profile.IsSuperAdmin) errors["roles"] = new[] { "Only a Super Admin can grant the Super Admin role." };
            if (!def.GlobalScope && (r.PlantId is not { } p || !scope.Contains(p))) errors["roles"] = new[] { "Roles can only be granted for plants you manage." };
        }
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        AppUser user;
        var created = id is null;
        if (id is { } existingId)
        {
            if (await users.FindByIdAsync(existingId.ToString()) is not { } found) return Results.NotFound();
            if (!await CanManageAsync(profile, existingId, db)) return Results.Forbid();
            if (existingId == profile.UserId && !input.IsActive) return Results.ValidationProblem(new Dictionary<string, string[]> { ["isActive"] = new[] { "You cannot deactivate your own account." } });
            user = found;
        }
        else
        {
            if (string.IsNullOrEmpty(input.Password)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["password"] = new[] { "Set a first password for the user." } });
            user = new AppUser { CreatedUtc = clock.GetUtcNow().UtcDateTime, MustChangePassword = true };
        }

        var wasActive = user.IsActive;
        user.UserName = userName;
        user.Email = string.IsNullOrWhiteSpace(input.Email) ? null : input.Email.Trim();
        user.DisplayName = input.DisplayName.Trim();
        user.IsActive = input.IsActive;
        user.PreferredLanguage = string.IsNullOrWhiteSpace(input.PreferredLanguage) ? "en" : input.PreferredLanguage;

        var result = created ? await users.CreateAsync(user, input.Password!) : await users.UpdateAsync(user);
        if (!result.Succeeded)
            return Results.ValidationProblem(result.Errors.GroupBy(e => e.Code.Contains("Password") ? "password" : e.Code.Contains("Email") ? "email" : "userName")
                .ToDictionary(x => x.Key, x => x.Select(e => e.Description).ToArray()));
        if (wasActive && !user.IsActive) await users.UpdateSecurityStampAsync(user);

        // Replace only the roles inside the caller's scope; anything another admin granted elsewhere is kept.
        var existing = await db.RoleAssignments.Where(a => a.UserId == user.Id).ToListAsync();
        db.RoleAssignments.RemoveRange(existing.Where(a => profile.IsSuperAdmin || (a.PlantId is { } p && scope.Contains(p))));
        db.RoleAssignments.AddRange(roles.Select(r => new UserRoleAssignment
        {
            UserId = user.Id, RoleKey = Roles.Find(r.RoleKey)!.Key, PlantId = Roles.Find(r.RoleKey)!.GlobalScope ? null : r.PlantId,
            CreatedUtc = clock.GetUtcNow().UtcDateTime, CreatedBy = profile.UserId,
        }));
        await db.SaveChangesAsync();

        if (input.MachineIds is { } machineIds)
        {
            var inScope = await mdb.Machines.AsNoTracking().Where(m => scope.Contains(m.PlantId)).Select(m => m.Id).ToListAsync();
            var inScopeSet = inScope.ToHashSet();
            await mdb.MachineAssignments.Where(a => a.UserId == user.Id && inScope.Contains(a.MachineId)).ExecuteDeleteAsync();
            mdb.MachineAssignments.AddRange(machineIds.Distinct().Where(inScopeSet.Contains).Select(m => new UserMachineAssignment { UserId = user.Id, MachineId = m }));
            await mdb.SaveChangesAsync();
        }

        access.Invalidate(user.Id);
        await audit.WriteAsync(http.Audit(), created ? AuditActions.UserCreated : (!user.IsActive && wasActive ? AuditActions.UserDeactivated : AuditActions.UserUpdated),
            "user", user.Id.ToString(), details: new { user.UserName, user.DisplayName, user.IsActive, roles, machines = input.MachineIds?.Count });

        return Results.Ok(new { user.Id });
    }

    // --------------------------------------------------------------- machines

    private static void MapMachines(RouteGroupBuilder g)
    {
        var p = g.MapGroup("/plants/{plantId:guid}/machines");

        p.MapGet("", async (Guid plantId, HttpContext http, MachineAdminService svc) =>
        {
            if ((await http.ProfileAsync()).RequirePlant(Permissions.MachinesManage, plantId) is { } denied) return denied;
            return Results.Ok((await svc.ListAsync(plantId)).Select(AdminMachineDto));
        }).RequirePermission(Permissions.MachinesManage);

        p.MapPost("", (Guid plantId, MachineInput input, HttpContext http, MachineAdminService svc, AuditService audit) =>
            SaveMachineAsync(plantId, null, input, http, svc, audit)).RequirePermission(Permissions.MachinesManage);

        p.MapPut("/{id:guid}", (Guid plantId, Guid id, MachineInput input, HttpContext http, MachineAdminService svc, AuditService audit) =>
            SaveMachineAsync(plantId, id, input, http, svc, audit)).RequirePermission(Permissions.MachinesManage);
    }

    private static object AdminMachineDto(Machine m) => new
    {
        m.Id, m.PlantId, m.LineId, m.MachineNumber, m.DisplayName, m.SortOrder, m.IsActive, m.HeartbeatTopic,
        Lamps = m.Lamps.OrderBy(l => l.Position).Select(l => new { l.Position, l.Color, l.Signal, l.Topic }),
    };

    private static async Task<IResult> SaveMachineAsync(Guid plantId, Guid? id, MachineInput input, HttpContext http, MachineAdminService svc, AuditService audit)
    {
        if ((await http.ProfileAsync()).RequirePlant(Permissions.MachinesManage, plantId) is { } denied) return denied;
        var result = await svc.SaveAsync(input with { Id = id, PlantId = plantId });
        if (result.Ok)
            await audit.WriteAsync(http.Audit(), AuditActions.MachineSaved, "machine", result.Value!.Id.ToString(), plantId, input with { Id = result.Value.Id, PlantId = plantId });
        return result.ToResult(AdminMachineDto);
    }

    // ---------------------------------------------------------------- layouts

    private static void MapLayouts(RouteGroupBuilder g)
    {
        var p = g.MapGroup("/plants/{plantId:guid}/layouts");

        p.MapGet("", async (Guid plantId, HttpContext http, LayoutService svc) =>
        {
            if ((await http.ProfileAsync()).RequirePlant(Permissions.LayoutsManage, plantId) is { } denied) return denied;
            return Results.Ok((await svc.ListAsync(plantId)).Select(l => MonitoringEndpoints.LayoutDto(l)));
        }).RequirePermission(Permissions.LayoutsManage);

        p.MapPost("", (Guid plantId, LayoutInput input, HttpContext http, LayoutService svc, AuditService audit) =>
            SaveLayoutAsync(plantId, null, input, http, svc, audit)).RequirePermission(Permissions.LayoutsManage);

        p.MapPut("/{id:guid}", (Guid plantId, Guid id, LayoutInput input, HttpContext http, LayoutService svc, AuditService audit) =>
            SaveLayoutAsync(plantId, id, input, http, svc, audit)).RequirePermission(Permissions.LayoutsManage);

        p.MapDelete("/{id:guid}", async (Guid plantId, Guid id, HttpContext http, LayoutService svc, AuditService audit) =>
        {
            if ((await http.ProfileAsync()).RequirePlant(Permissions.LayoutsManage, plantId) is { } denied) return denied;
            if (!await svc.DeleteAsync(plantId, id)) return Results.NotFound();
            await audit.WriteAsync(http.Audit(), AuditActions.LayoutDeleted, "layout", id.ToString(), plantId);
            return Results.NoContent();
        }).RequirePermission(Permissions.LayoutsManage);
    }

    private static async Task<IResult> SaveLayoutAsync(Guid plantId, Guid? id, LayoutInput input, HttpContext http, LayoutService svc, AuditService audit)
    {
        var profile = await http.ProfileAsync();
        if (profile.RequirePlant(Permissions.LayoutsManage, plantId) is { } denied) return denied;
        var result = await svc.SaveAsync(input with { Id = id, PlantId = plantId }, profile.UserId);
        if (result.Ok)
            await audit.WriteAsync(http.Audit(), AuditActions.LayoutSaved, "layout", result.Value!.Id.ToString(), plantId,
                new { result.Value.Name, result.Value.Rows, result.Value.Columns, cells = result.Value.Cells.Count, result.Value.IsDefault });
        return result.ToResult(l => MonitoringEndpoints.LayoutDto(l));
    }

    // ----------------------------------------------------------- organisation

    private static void MapOrganisation(RouteGroupBuilder g)
    {
        g.MapGet("/plants", async (HttpContext http, PlatformDbContext db) =>
        {
            var profile = await http.ProfileAsync();
            var ids = profile.Plants.Select(p => p.PlantId).ToList();
            var plants = await db.Plants.AsNoTracking().Include(p => p.Sections).ThenInclude(s => s.Lines)
                .Where(p => profile.IsSuperAdmin || ids.Contains(p.Id)).OrderBy(p => p.Name).ToListAsync();
            return Results.Ok(plants.Select(p => new
            {
                p.Id, p.Code, p.Name, p.TimeZone, p.IsActive,
                Sections = p.Sections.OrderBy(s => s.SortOrder).Select(s => new
                {
                    s.Id, s.Name, s.SortOrder,
                    Lines = s.Lines.OrderBy(l => l.SortOrder).Select(l => new { l.Id, l.Code, l.Name, l.SortOrder, l.SectionId }),
                }),
            }));
        }).RequireAuthorization();

        g.MapPost("/plants", async (PlantInput input, HttpContext http, PlatformDbContext db, AuditService audit, TimeProvider clock) =>
        {
            if (!(await http.ProfileAsync()).IsSuperAdmin) return Results.Forbid();
            if (ValidatePlant(input) is { } invalid) return invalid;
            if (await db.Plants.AnyAsync(p => p.Code == input.Code.Trim())) return Results.ValidationProblem(new Dictionary<string, string[]> { ["code"] = new[] { "This code is already used." } });
            var plant = new Plant { Code = input.Code.Trim(), Name = input.Name.Trim(), TimeZone = input.TimeZone, IsActive = input.IsActive, CreatedUtc = clock.GetUtcNow().UtcDateTime };
            db.Plants.Add(plant);
            await db.SaveChangesAsync();
            await audit.WriteAsync(http.Audit(), AuditActions.PlantSaved, "plant", plant.Id.ToString(), plant.Id, input);
            return Results.Ok(new { plant.Id });
        }).RequirePermission(Permissions.OrganisationManage);

        g.MapPut("/plants/{id:guid}", async (Guid id, PlantInput input, HttpContext http, PlatformDbContext db, AuditService audit) =>
        {
            if ((await http.ProfileAsync()).RequirePlant(Permissions.OrganisationManage, id) is { } denied) return denied;
            if (ValidatePlant(input) is { } invalid) return invalid;
            if (await db.Plants.FindAsync(id) is not { } plant) return Results.NotFound();
            plant.Name = input.Name.Trim();
            plant.TimeZone = input.TimeZone;
            plant.IsActive = input.IsActive;
            await db.SaveChangesAsync();
            await audit.WriteAsync(http.Audit(), AuditActions.PlantSaved, "plant", id.ToString(), id, input);
            return Results.NoContent();
        }).RequirePermission(Permissions.OrganisationManage);

        g.MapPost("/plants/{plantId:guid}/sections", async (Guid plantId, SectionInput input, HttpContext http, PlatformDbContext db, AuditService audit) =>
        {
            if ((await http.ProfileAsync()).RequirePlant(Permissions.OrganisationManage, plantId) is { } denied) return denied;
            if (string.IsNullOrWhiteSpace(input.Name)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = new[] { "Enter a name." } });
            var s = new Section { PlantId = plantId, Name = input.Name.Trim(), SortOrder = input.SortOrder };
            db.Sections.Add(s);
            await db.SaveChangesAsync();
            await audit.WriteAsync(http.Audit(), AuditActions.SectionSaved, "section", s.Id.ToString(), plantId, input);
            return Results.Ok(new { s.Id });
        }).RequirePermission(Permissions.OrganisationManage);

        g.MapPost("/plants/{plantId:guid}/lines", async (Guid plantId, LineInput input, HttpContext http, PlatformDbContext db, AuditService audit) =>
        {
            if ((await http.ProfileAsync()).RequirePlant(Permissions.OrganisationManage, plantId) is { } denied) return denied;
            if (!await db.Sections.AnyAsync(s => s.Id == input.SectionId && s.PlantId == plantId)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["sectionId"] = new[] { "Choose a section of this plant." } });
            if (string.IsNullOrWhiteSpace(input.Name)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = new[] { "Enter a name." } });
            var l = new Line { SectionId = input.SectionId, Code = input.Code?.Trim() ?? "", Name = input.Name.Trim(), SortOrder = input.SortOrder };
            db.Lines.Add(l);
            await db.SaveChangesAsync();
            await audit.WriteAsync(http.Audit(), AuditActions.LineSaved, "line", l.Id.ToString(), plantId, input);
            return Results.Ok(new { l.Id });
        }).RequirePermission(Permissions.OrganisationManage);
    }

    private static IResult? ValidatePlant(PlantInput input)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(input.Code) || input.Code.Length > 32) errors["code"] = new[] { "Enter a code of up to 32 characters." };
        if (string.IsNullOrWhiteSpace(input.Name)) errors["name"] = new[] { "Enter a name." };
        try { TimeZoneInfo.FindSystemTimeZoneById(input.TimeZone ?? ""); }
        catch { errors["timeZone"] = new[] { "Enter a valid time zone, for example Asia/Kolkata." }; }
        return errors.Count > 0 ? Results.ValidationProblem(errors) : null;
    }

    // ------------------------------------------------------------------ audit

    private static void MapAudit(RouteGroupBuilder g)
    {
        g.MapGet("/audit", async (Guid? plantId, long? before, int? take, HttpContext http, PlatformDbContext db) =>
        {
            var profile = await http.ProfileAsync();
            var scope = profile.PlantsWith(Permissions.AuditView).ToList();
            var q = db.AuditEntries.AsNoTracking().AsQueryable();
            // Plant-scoped readers see their plants' entries; platform-wide entries (sign-ins, users) need Super Admin.
            if (!profile.IsSuperAdmin) q = q.Where(a => a.PlantId != null && scope.Contains(a.PlantId.Value));
            if (plantId is { } p) q = q.Where(a => a.PlantId == p);
            if (before is { } b) q = q.Where(a => a.Id < b);
            var rows = await q.OrderByDescending(a => a.Id).Take(Math.Clamp(take ?? 100, 1, 500)).ToListAsync();
            return Results.Ok(rows);
        }).RequirePermission(Permissions.AuditView);

        g.MapGet("/audit/verify", async (HttpContext http, AuditService audit) =>
        {
            if (!(await http.ProfileAsync()).IsSuperAdmin) return Results.Forbid();
            var broken = await audit.VerifyChainAsync(http.RequestAborted);
            return Results.Ok(new { Intact = broken is null, FirstBrokenId = broken });
        }).RequirePermission(Permissions.AuditView);
    }
}
