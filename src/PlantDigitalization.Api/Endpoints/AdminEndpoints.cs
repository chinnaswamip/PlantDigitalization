using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Organisation;
using PlantDigitalization.Platform.Portal;
using PlantDigitalization.Platform.Security;

namespace PlantDigitalization.Api.Endpoints;

public sealed record RoleGrantInput(Guid RoleId, Guid? PlantId);

public sealed record UserInput(
    [property: Required, StringLength(100, MinimumLength = 3)] string UserName,
    [property: EmailAddress, StringLength(256)] string? Email,
    [property: Required, StringLength(200)] string DisplayName,
    bool IsActive,
    [property: StringLength(PasswordPolicyValidator.MaxLength)] string? Password,
    [property: StringLength(16)] string? PreferredLanguage,
    IReadOnlyList<RoleGrantInput> Roles);

public sealed record ResetPasswordInput([property: Required, StringLength(PasswordPolicyValidator.MaxLength)] string NewPassword);

public sealed record RoleInput(
    [property: Required, StringLength(64, MinimumLength = 2), RegularExpression("^[a-z0-9-]+$")] string Key,
    [property: Required, StringLength(100)] string Name,
    [property: StringLength(500)] string? Description,
    bool IsActive,
    bool RequiresDataScope,
    [property: Range(1, 24 * 60)] int? IdleTimeoutMinutes,
    [property: Range(1, 24 * 30)] int? AbsoluteTimeoutHours,
    IReadOnlyList<string> Permissions);

public sealed record ScopeRuleInput([property: Required, StringLength(64)] string Type, [property: StringLength(128)] string? Value);

public sealed record ScopesInput([property: Required, StringLength(64)] string ModuleKey, IReadOnlyList<ScopeRuleInput> Rules);

public sealed record ModuleInput(
    [property: Required, StringLength(100)] string DisplayName,
    [property: StringLength(500)] string? Description,
    [property: Required, StringLength(40), RegularExpression("^[a-z0-9-]+$")] string Icon,
    [property: Range(0, 10_000)] int SortOrder,
    bool IsActive);

public sealed record PlantInput(
    [property: Required, StringLength(32)] string Code,
    [property: Required, StringLength(200)] string Name,
    [property: Required, StringLength(64)] string TimeZone,
    bool IsActive);

public sealed record SectionInput([property: Required, StringLength(200)] string Name, int SortOrder);

public sealed record LineInput(Guid SectionId, [property: StringLength(32)] string? Code, [property: Required, StringLength(200)] string Name, int SortOrder);

public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/admin").AddEndpointFilter<ValidationFilter>();
        MapRoles(g);
        MapUsers(g);
        MapScopes(g);
        MapModules(g);
        MapSessions(g);
        MapOrganisation(g);
        MapAudit(g);
    }

    private static IResult Invalid(string field, string message) => ModuleResults.Invalid(field, message);

    // ------------------------------------------------------------------ roles and permissions

    private static void MapRoles(RouteGroupBuilder g)
    {
        g.MapGet("/permissions", async (PlatformDbContext db) =>
        {
            var modules = await db.Modules.AsNoTracking().ToDictionaryAsync(m => m.Key, m => m.DisplayName);
            var perms = await db.PermissionDefinitions.AsNoTracking().Where(p => !p.IsRetired).OrderBy(p => p.Key).ToListAsync();
            return Results.Ok(perms.GroupBy(p => p.ModuleKey).Select(x => new
            {
                ModuleKey = x.Key,
                ModuleName = x.Key == Permissions.ModuleKey ? "Administration" : modules.GetValueOrDefault(x.Key, x.Key),
                Permissions = x.Select(p => new { p.Key, p.Name, p.Description }),
            }).OrderBy(x => x.ModuleKey == Permissions.ModuleKey ? 0 : 1).ThenBy(x => x.ModuleName));
        }).RequireAnyPermission(Permissions.RolesManage, Permissions.UsersManage);

        g.MapGet("/roles", async (PlatformDbContext db) =>
        {
            var roles = await db.PortalRoles.AsNoTracking().Include(r => r.Permissions).OrderBy(r => r.IsSystem ? 0 : 1).ThenBy(r => r.Name).ToListAsync();
            var holders = await db.PortalUserRoles.AsNoTracking().GroupBy(u => u.RoleId).Select(x => new { x.Key, Count = x.Select(u => u.UserId).Distinct().Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);
            return Results.Ok(roles.Select(r => RoleDto(r, holders.GetValueOrDefault(r.Id))));
        }).RequireAnyPermission(Permissions.RolesManage, Permissions.UsersManage);

        g.MapPost("/roles", (RoleInput input, HttpContext http, PlatformDbContext db, AuditService audit, TimeProvider clock) =>
            SaveRoleAsync(null, input, http, db, audit, clock)).RequirePermission(Permissions.RolesManage);

        g.MapPut("/roles/{id:guid}", (Guid id, RoleInput input, HttpContext http, PlatformDbContext db, AuditService audit, TimeProvider clock) =>
            SaveRoleAsync(id, input, http, db, audit, clock)).RequirePermission(Permissions.RolesManage);

        g.MapDelete("/roles/{id:guid}", async (Guid id, HttpContext http, PlatformDbContext db, AuditService audit) =>
        {
            var role = await db.PortalRoles.FirstOrDefaultAsync(r => r.Id == id);
            if (role is null) return ModuleResults.NotFound();
            if (role.IsSystem) return Invalid("role", "System roles cannot be deleted. Deactivate it instead.");
            if (await db.PortalUserRoles.AnyAsync(u => u.RoleId == id)) return Invalid("role", "Remove this role from its users first.");
            db.PortalRoles.Remove(role);
            await db.SaveChangesAsync();
            AccessService.InvalidateAll();
            await audit.WriteAsync(http.Audit(), AuditActions.RoleDeleted, "role", id.ToString(), details: new { role.Key, role.Name });
            return Results.NoContent();
        }).RequirePermission(Permissions.RolesManage);
    }

    private static object RoleDto(Role r, int holders) => new
    {
        r.Id, r.Key, r.Name, r.Description, r.IsSystem, r.IsActive, r.IsGlobal, r.RequiresDataScope, r.IdleTimeoutMinutes, r.AbsoluteTimeoutHours,
        Permissions = r.Key == Roles.SuperAdmin ? new[] { "*" } : r.Permissions.Select(p => p.PermissionKey).OrderBy(p => p).ToArray(),
        Holders = holders,
    };

    private static async Task<IResult> SaveRoleAsync(Guid? id, RoleInput input, HttpContext http, PlatformDbContext db, AuditService audit, TimeProvider clock)
    {
        var profile = await http.ProfileAsync();
        var live = await db.PermissionDefinitions.AsNoTracking().Where(p => !p.IsRetired).Select(p => p.Key).ToListAsync();
        var wanted = (input.Permissions ?? Array.Empty<string>()).Distinct().ToList();
        if (wanted.FirstOrDefault(p => !live.Contains(p)) is { } unknown) return Invalid("permissions", $"Unknown permission '{unknown}'.");
        // Nobody can create a role more powerful than themselves.
        if (!profile.IsSuperAdmin && wanted.FirstOrDefault(p => !profile.Has(p)) is { } notHeld)
            return Invalid("permissions", $"You can only include permissions you hold yourself ('{notHeld}').");

        var now = clock.GetUtcNow().UtcDateTime;
        Role role;
        if (id is { } existing)
        {
            var found = await db.PortalRoles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == existing);
            if (found is null) return ModuleResults.NotFound();
            if (found.Key == Roles.SuperAdmin) return Invalid("role", "The Super Admin role always has every permission and cannot be changed.");
            if (found.IsSystem && !profile.IsSuperAdmin) return Results.Problem(statusCode: 403, title: "Only a Super Admin can change system roles.");
            if (!profile.IsSuperAdmin && found.Permissions.FirstOrDefault(p => !profile.Has(p.PermissionKey)) is { } held)
                return Results.Problem(statusCode: 403, title: $"This role includes '{held.PermissionKey}', which you do not hold.");
            role = found;
        }
        else
        {
            if (await db.PortalRoles.AnyAsync(r => r.Key == input.Key)) return Invalid("key", "This key is already used.");
            role = new Role { Key = input.Key, CreatedUtc = now };
            db.PortalRoles.Add(role);
        }

        var before = id is null ? null : RoleDto(role, 0);
        role.Name = input.Name.Trim();
        role.Description = input.Description?.Trim() ?? "";
        role.IsActive = input.IsActive;
        role.RequiresDataScope = input.RequiresDataScope;
        role.IdleTimeoutMinutes = input.IdleTimeoutMinutes;
        role.AbsoluteTimeoutHours = input.AbsoluteTimeoutHours;
        role.UpdatedUtc = now;
        role.Permissions.RemoveAll(p => !wanted.Contains(p.PermissionKey));
        foreach (var p in wanted.Where(p => role.Permissions.All(x => x.PermissionKey != p)))
            role.Permissions.Add(new RolePermission { RoleId = role.Id, PermissionKey = p });

        await db.SaveChangesAsync();
        AccessService.InvalidateAll();
        await audit.WriteAsync(http.Audit(), AuditActions.RoleSaved, "role", role.Id.ToString(), details: new { before, after = RoleDto(role, 0) });
        return Results.Ok(new { role.Id });
    }

    // ------------------------------------------------------------------ users

    private static void MapUsers(RouteGroupBuilder g)
    {
        g.MapGet("/users", async (Guid? plantId, HttpContext http, PlatformDbContext db) =>
        {
            var profile = await http.ProfileAsync();
            var scope = profile.PlantsWith(Permissions.UsersManage).ToHashSet();
            if (plantId is { } p && !scope.Contains(p)) return Results.Problem(statusCode: 403, title: "You do not manage users of this plant.");

            var grants = await db.PortalUserRoles.AsNoTracking().Include(r => r.Role).ToListAsync();
            var users = await db.Users.AsNoTracking().OrderBy(u => u.UserName).ToListAsync();
            var now = DateTime.UtcNow;
            var sessions = await db.Sessions.AsNoTracking().Where(s => s.RevokedUtc == null && s.IdleExpiresUtc > now && s.AbsoluteExpiresUtc > now)
                .GroupBy(s => s.UserId).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);

            var visible = users.Where(u =>
            {
                var mine = grants.Where(a => a.UserId == u.Id).ToList();
                if (profile.IsSuperAdmin) return plantId is null || mine.Any(a => a.PlantId == plantId);
                if (mine.Any(a => a.Role!.IsGlobal)) return false;
                // Plant admins see users who hold roles in their plants, plus users with no roles yet.
                return mine.Count == 0 ? plantId is null : mine.Any(a => a.PlantId is { } ap && scope.Contains(ap) && (plantId is null || ap == plantId));
            });

            return Results.Ok(visible.Select(u => new
            {
                u.Id, u.UserName, u.Email, u.DisplayName, u.IsActive, u.PreferredLanguage, u.LastSignInUtc, u.CreatedUtc, u.PasswordChangedUtc,
                LockedOut = u.LockoutEnd is { } le && le > DateTimeOffset.UtcNow,
                u.MustChangePassword,
                ActiveSessions = sessions.GetValueOrDefault(u.Id),
                Roles = grants.Where(a => a.UserId == u.Id).Select(a => new { a.RoleId, RoleKey = a.Role!.Key, RoleName = a.Role.Name, a.PlantId }),
            }));
        }).RequirePermission(Permissions.UsersManage);

        g.MapPost("/users", (UserInput input, HttpContext http, UserManager<AppUser> users, PlatformDbContext db,
            AccessService access, SessionService sessions, AuditService audit, TimeProvider clock) =>
            SaveUserAsync(null, input, http, users, db, access, sessions, audit, clock)).RequirePermission(Permissions.UsersManage);

        g.MapPut("/users/{id:guid}", (Guid id, UserInput input, HttpContext http, UserManager<AppUser> users, PlatformDbContext db,
            AccessService access, SessionService sessions, AuditService audit, TimeProvider clock) =>
            SaveUserAsync(id, input, http, users, db, access, sessions, audit, clock)).RequirePermission(Permissions.UsersManage);

        g.MapPost("/users/{id:guid}/reset-password", async (Guid id, ResetPasswordInput input, HttpContext http,
            UserManager<AppUser> users, PlatformDbContext db, SessionService sessions, AuditService audit, TimeProvider clock) =>
        {
            var profile = await http.ProfileAsync();
            if (await users.FindByIdAsync(id.ToString()) is not { } user || !await CanManageAsync(profile, id, db)) return ModuleResults.NotFound();

            var token = await users.GeneratePasswordResetTokenAsync(user);
            var result = await users.ResetPasswordAsync(user, token, input.NewPassword);
            if (!result.Succeeded) return Results.ValidationProblem(new Dictionary<string, string[]> { ["newPassword"] = result.Errors.Select(e => e.Description).ToArray() });

            user.MustChangePassword = true;
            user.PasswordChangedUtc = user.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
            user.UpdatedBy = profile.UserId;
            await users.SetLockoutEndDateAsync(user, null);
            await users.ResetAccessFailedCountAsync(user);
            await users.UpdateAsync(user);
            await sessions.RevokeAllAsync(user.Id, SessionReasons.PasswordReset);
            await audit.WriteAsync(http.Audit(), AuditActions.UserPasswordReset, "user", id.ToString());
            return Results.NoContent();
        }).RequirePermission(Permissions.UsersManage).RequireRateLimiting(AuthEndpoints.SensitiveRateLimit);
    }

    /// <summary>A plant admin may manage a user only when every role the user holds is a plant role inside the admin's plants.</summary>
    internal static async Task<bool> CanManageAsync(AccessProfile profile, Guid userId, PlatformDbContext db)
    {
        if (profile.IsSuperAdmin) return true;
        var scope = profile.PlantsWith(Permissions.UsersManage).Concat(profile.PlantsWith(Permissions.ScopesManage))
            .Concat(profile.PlantsWith(Permissions.SessionsManage)).ToHashSet();
        var theirs = await db.PortalUserRoles.AsNoTracking().Include(r => r.Role).Where(a => a.UserId == userId).ToListAsync();
        return theirs.All(a => !a.Role!.IsGlobal && a.PlantId is { } p && scope.Contains(p));
    }

    private static async Task<IResult> SaveUserAsync(Guid? id, UserInput input, HttpContext http, UserManager<AppUser> users,
        PlatformDbContext db, AccessService access, SessionService sessions, AuditService audit, TimeProvider clock)
    {
        var profile = await http.ProfileAsync();
        var scope = profile.PlantsWith(Permissions.UsersManage).ToHashSet();
        var now = clock.GetUtcNow().UtcDateTime;

        var grants = (input.Roles ?? Array.Empty<RoleGrantInput>()).DistinctBy(r => (r.RoleId, r.PlantId)).ToList();
        var roleIds = grants.Select(r => r.RoleId).ToList();
        var roles = await db.PortalRoles.AsNoTracking().Include(r => r.Permissions).Where(r => roleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id);
        foreach (var grant in grants)
        {
            if (!roles.TryGetValue(grant.RoleId, out var role)) return Invalid("roles", "Unknown role.");
            if (role.IsGlobal && !profile.IsSuperAdmin) return Invalid("roles", $"Only a Super Admin can grant '{role.Name}'.");
            if (!role.IsGlobal && (grant.PlantId is not { } plant || !scope.Contains(plant))) return Invalid("roles", "Roles can only be granted for plants you manage.");
            // No escalation: a plant admin can only grant roles whose permissions they hold in that plant.
            if (!profile.IsSuperAdmin && role.Permissions.FirstOrDefault(p => !profile.Has(p.PermissionKey, grant.PlantId!.Value)) is { } missing)
                return Invalid("roles", $"You cannot grant '{role.Name}': it includes '{missing.PermissionKey}', which you do not hold in that plant.");
        }

        AppUser user;
        var created = id is null;
        if (id is { } existingId)
        {
            if (await users.FindByIdAsync(existingId.ToString()) is not { } found || !await CanManageAsync(profile, existingId, db)) return ModuleResults.NotFound();
            if (existingId == profile.UserId && !input.IsActive) return Invalid("isActive", "You cannot deactivate your own account.");
            user = found;
        }
        else
        {
            if (string.IsNullOrEmpty(input.Password)) return Invalid("password", "Set a first password for the user.");
            user = new AppUser { CreatedUtc = now, CreatedBy = profile.UserId, MustChangePassword = true, PasswordChangedUtc = now };
        }

        var wasActive = user.IsActive;
        user.UserName = input.UserName.Trim();
        user.Email = string.IsNullOrWhiteSpace(input.Email) ? null : input.Email.Trim();
        user.DisplayName = input.DisplayName.Trim();
        user.IsActive = input.IsActive;
        user.PreferredLanguage = string.IsNullOrWhiteSpace(input.PreferredLanguage) ? "en" : input.PreferredLanguage;
        user.UpdatedUtc = now;
        user.UpdatedBy = profile.UserId;
        if (wasActive && !user.IsActive) user.DeactivatedUtc = now;
        if (!wasActive && user.IsActive) user.DeactivatedUtc = null;

        // Never leave the installation without an active Super Admin.
        if (!created && (!user.IsActive || !grants.Any(gr => roles[gr.RoleId].Key == Roles.SuperAdmin)) && profile.IsSuperAdmin)
        {
            var superAdmins = await db.PortalUserRoles.AsNoTracking().Where(r => r.Role!.Key == Roles.SuperAdmin && r.UserId != user.Id)
                .Join(db.Users.Where(u => u.IsActive), r => r.UserId, u => u.Id, (r, u) => u.Id).AnyAsync();
            var isSuper = await db.PortalUserRoles.AnyAsync(r => r.UserId == user.Id && r.Role!.Key == Roles.SuperAdmin);
            if (isSuper && !superAdmins) return Invalid("roles", "This is the last active Super Admin. Make someone else Super Admin first.");
        }

        var result = created ? await users.CreateAsync(user, input.Password!) : await users.UpdateAsync(user);
        if (!result.Succeeded)
            return Results.ValidationProblem(result.Errors.GroupBy(e => e.Code.Contains("Password") ? "password" : e.Code.Contains("Email") ? "email" : "userName")
                .ToDictionary(x => x.Key, x => x.Select(e => e.Description).ToArray()));

        // Replace only the grants inside the caller's reach; anything another admin granted elsewhere is kept.
        var existing = await db.PortalUserRoles.Include(r => r.Role).Where(a => a.UserId == user.Id).ToListAsync();
        var before = existing.Select(a => new { a.Role!.Key, a.PlantId }).ToList();
        db.PortalUserRoles.RemoveRange(existing.Where(a => profile.IsSuperAdmin || (!a.Role!.IsGlobal && a.PlantId is { } p && scope.Contains(p))));
        db.PortalUserRoles.AddRange(grants.Select(r => new UserRole
        {
            UserId = user.Id, RoleId = r.RoleId, PlantId = roles[r.RoleId].IsGlobal ? null : r.PlantId, CreatedUtc = now, CreatedBy = profile.UserId,
        }));
        await db.SaveChangesAsync();

        if (wasActive && !user.IsActive) await sessions.RevokeAllAsync(user.Id, SessionReasons.Deactivated);
        access.Invalidate(user.Id);
        await audit.WriteAsync(http.Audit(), created ? AuditActions.UserCreated : (!user.IsActive && wasActive ? AuditActions.UserDeactivated : AuditActions.UserUpdated),
            "user", user.Id.ToString(), details: new
            {
                user.UserName, user.DisplayName, user.IsActive,
                rolesBefore = before, rolesAfter = grants.Select(r => new { roles[r.RoleId].Key, r.PlantId }),
            });

        return Results.Ok(new { user.Id });
    }

    // ------------------------------------------------------------------ data scope

    private static void MapScopes(RouteGroupBuilder g)
    {
        // Which scope types each module offers.
        g.MapGet("/scopes/types", async (PlatformDbContext db, ModuleCatalog catalog) =>
        {
            var names = await db.Modules.AsNoTracking().ToDictionaryAsync(m => m.Key, m => m.DisplayName);
            return Results.Ok(catalog.Modules.Select(m => new
            {
                ModuleKey = m.Info.Key,
                ModuleName = names.GetValueOrDefault(m.Info.Key, m.Info.DisplayName),
                Types = m.ScopeTypes,
            }));
        }).RequirePermission(Permissions.ScopesManage);

        // The values an admin may choose: only inside the plants where they manage scopes.
        g.MapGet("/scopes/values", async (string moduleKey, string type, HttpContext http, ModuleCatalog catalog, IOrganisationDirectory org) =>
        {
            var profile = await http.ProfileAsync();
            var values = await ScopeValuesAsync(profile, moduleKey, type, http.RequestServices, catalog, org, http.RequestAborted);
            return values is null ? ModuleResults.NotFound() : Results.Ok(values);
        }).RequirePermission(Permissions.ScopesManage);

        g.MapGet("/users/{id:guid}/scopes", async (Guid id, HttpContext http, PlatformDbContext db) =>
        {
            var profile = await http.ProfileAsync();
            if (!await CanManageAsync(profile, id, db)) return ModuleResults.NotFound();
            var rows = await db.UserDataScopes.AsNoTracking().Where(s => s.UserId == id).OrderBy(s => s.ModuleKey).ThenBy(s => s.ScopeType).ToListAsync();
            return Results.Ok(rows.Select(s => new { s.ModuleKey, Type = s.ScopeType, Value = s.ScopeValue }));
        }).RequirePermission(Permissions.ScopesManage);

        g.MapPut("/users/{id:guid}/scopes", async (Guid id, ScopesInput input, HttpContext http, PlatformDbContext db, ModuleCatalog catalog,
            IOrganisationDirectory org, AccessService access, AuditService audit, TimeProvider clock) =>
        {
            var profile = await http.ProfileAsync();
            if (!await CanManageAsync(profile, id, db) || !await db.Users.AnyAsync(u => u.Id == id)) return ModuleResults.NotFound();
            var module = catalog.Find(input.ModuleKey);
            if (module is null) return Invalid("moduleKey", "Unknown module.");

            var rules = (input.Rules ?? Array.Empty<ScopeRuleInput>()).Select(r => (Type: r.Type, Value: r.Type == ScopeTypes.Own ? "" : (r.Value ?? "").Trim()))
                .Distinct().ToList();
            foreach (var type in rules.Select(r => r.Type).Distinct())
            {
                if (!module.ScopeTypes.Contains(type)) return Invalid("rules", $"'{type}' is not a scope type of this module.");
                if (type == ScopeTypes.Own) continue;
                var allowed = (await ScopeValuesAsync(profile, module.Info.Key, type, http.RequestServices, catalog, org, http.RequestAborted))!
                    .Select(v => v.Value).ToHashSet();
                var bad = rules.Where(r => r.Type == type && !allowed.Contains(r.Value)).Select(r => r.Value).FirstOrDefault();
                if (bad is not null) return Invalid("rules", $"'{bad}' is not a value you can assign for '{type}'.");
            }

            var existing = await db.UserDataScopes.Where(s => s.UserId == id && s.ModuleKey == module.Info.Key).ToListAsync();
            var before = existing.Select(s => new { s.ScopeType, s.ScopeValue }).ToList();
            db.UserDataScopes.RemoveRange(existing);
            var now = clock.GetUtcNow().UtcDateTime;
            db.UserDataScopes.AddRange(rules.Select(r => new UserDataScope
            {
                UserId = id, ModuleKey = module.Info.Key, ScopeType = r.Type, ScopeValue = r.Value, CreatedUtc = now, CreatedBy = profile.UserId,
            }));
            await db.SaveChangesAsync();
            access.Invalidate(id);
            await audit.WriteAsync(http.Audit(), AuditActions.ScopesSaved, "user", id.ToString(), details: new { module = module.Info.Key, before, after = rules.Select(r => new { r.Type, r.Value }) });
            return Results.NoContent();
        }).RequirePermission(Permissions.ScopesManage);
    }

    private static async Task<IReadOnlyList<ScopeValue>?> ScopeValuesAsync(AccessProfile profile, string moduleKey, string type,
        IServiceProvider services, ModuleCatalog catalog, IOrganisationDirectory org, CancellationToken ct)
    {
        var module = catalog.Find(moduleKey);
        if (module is null || !module.ScopeTypes.Contains(type)) return null;
        var plants = profile.PlantsWith(Permissions.ScopesManage).ToList();
        var plantNames = (await org.PlantsAsync(plants, ct)).ToDictionary(p => p.Id, p => p.Name);
        string In(Guid plantId) => plantNames.Count > 1 ? $" ({plantNames.GetValueOrDefault(plantId)})" : "";

        return type switch
        {
            ScopeTypes.Own => Array.Empty<ScopeValue>(),
            ScopeTypes.Plant => plantNames.Select(p => new ScopeValue(p.Key.ToString(), p.Value, p.Key)).ToList(),
            ScopeTypes.Section => (await org.SectionsAsync(plants, ct)).Select(s => new ScopeValue(s.Id.ToString(), s.Name + In(s.PlantId), s.PlantId)).ToList(),
            ScopeTypes.Line => (await org.LinesAsync(plants, ct)).Select(l => new ScopeValue(l.Id.ToString(), (string.IsNullOrEmpty(l.Code) ? l.Name : $"{l.Code} {l.Name}") + In(l.PlantId), l.PlantId)).ToList(),
            _ => await module.ScopeValuesAsync(type, services, plants, ct),
        };
    }

    // ------------------------------------------------------------------ modules

    private static void MapModules(RouteGroupBuilder g)
    {
        g.MapGet("/modules", async (PlatformDbContext db) =>
        {
            var rows = await db.Modules.AsNoTracking().OrderBy(m => m.SortOrder).ThenBy(m => m.DisplayName).ToListAsync();
            var counts = await db.PermissionDefinitions.AsNoTracking().Where(p => !p.IsRetired).GroupBy(p => p.ModuleKey)
                .Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
            return Results.Ok(rows.Select(m => new { m.Key, m.DisplayName, m.Description, m.Icon, m.Route, m.SortOrder, m.IsActive, m.IsInstalled, m.UpdatedUtc, Permissions = counts.GetValueOrDefault(m.Key) }));
        }).RequirePermission(Permissions.ModulesManage);

        g.MapPut("/modules/{key}", async (string key, ModuleInput input, HttpContext http, PlatformDbContext db, PortalService portal, AuditService audit, TimeProvider clock) =>
        {
            var row = await db.Modules.FirstOrDefaultAsync(m => m.Key == key);
            if (row is null) return ModuleResults.NotFound();
            if (input.IsActive && !row.IsInstalled) return Invalid("isActive", "This module is not installed on the server.");
            var before = new { row.DisplayName, row.Description, row.Icon, row.SortOrder, row.IsActive };
            row.DisplayName = input.DisplayName.Trim();
            row.Description = input.Description?.Trim() ?? "";
            row.Icon = input.Icon;
            row.SortOrder = input.SortOrder;
            row.IsActive = input.IsActive;
            row.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync();
            portal.InvalidateModules();
            AccessService.InvalidateAll();
            await audit.WriteAsync(http.Audit(), AuditActions.ModuleSaved, "module", key, details: new { before, after = input });
            return Results.NoContent();
        }).RequirePermission(Permissions.ModulesManage);
    }

    // ------------------------------------------------------------------ sessions

    private static void MapSessions(RouteGroupBuilder g)
    {
        g.MapGet("/sessions", async (Guid? userId, HttpContext http, PlatformDbContext db, TimeProvider clock) =>
        {
            var profile = await http.ProfileAsync();
            var now = clock.GetUtcNow().UtcDateTime;
            var q = db.Sessions.AsNoTracking().Where(s => s.RevokedUtc == null && s.IdleExpiresUtc > now && s.AbsoluteExpiresUtc > now);
            if (userId is { } u) q = q.Where(s => s.UserId == u);
            var rows = await q.OrderByDescending(s => s.LastSeenUtc).Take(500)
                .Join(db.Users, s => s.UserId, u => u.Id, (s, u) => new { s.Id, s.UserId, u.UserName, u.DisplayName, s.CreatedUtc, s.LastSeenUtc, s.IdleExpiresUtc, s.AbsoluteExpiresUtc, s.IpAddress, s.UserAgent })
                .ToListAsync();
            var manageable = new List<object>();
            foreach (var r in rows) if (await CanManageAsync(profile, r.UserId, db)) manageable.Add(r);
            return Results.Ok(manageable);
        }).RequirePermission(Permissions.SessionsManage);

        g.MapDelete("/sessions/{id:guid}", async (Guid id, HttpContext http, PlatformDbContext db, SessionService sessions, AuditService audit) =>
        {
            var profile = await http.ProfileAsync();
            var row = await db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
            if (row is null || !await CanManageAsync(profile, row.UserId, db)) return ModuleResults.NotFound();
            await sessions.RevokeAsync(id, SessionReasons.RevokedByAdmin);
            await audit.WriteAsync(http.Audit(), AuditActions.SessionRevoked, "user", row.UserId.ToString(), details: new { session = id });
            return Results.NoContent();
        }).RequirePermission(Permissions.SessionsManage);

        g.MapPost("/users/{id:guid}/sessions/revoke-all", async (Guid id, HttpContext http, PlatformDbContext db, SessionService sessions, AuditService audit) =>
        {
            var profile = await http.ProfileAsync();
            if (!await CanManageAsync(profile, id, db)) return ModuleResults.NotFound();
            var n = await sessions.RevokeAllAsync(id, SessionReasons.RevokedByAdmin);
            await audit.WriteAsync(http.Audit(), AuditActions.SessionRevoked, "user", id.ToString(), details: new { all = true, count = n });
            return Results.Ok(new { revoked = n });
        }).RequirePermission(Permissions.SessionsManage);
    }

    // ------------------------------------------------------------------ organisation

    private static void MapOrganisation(RouteGroupBuilder g)
    {
        // Every signed-in user may read the structure of their own plants (pickers need it).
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
            if (!(await http.ProfileAsync()).IsSuperAdmin) return Results.Problem(statusCode: 403, title: "Only a Super Admin can add plants.");
            if (ValidatePlant(input) is { } invalid) return invalid;
            if (await db.Plants.AnyAsync(p => p.Code == input.Code.Trim())) return Invalid("code", "This code is already used.");
            var plant = new Plant { Code = input.Code.Trim(), Name = input.Name.Trim(), TimeZone = input.TimeZone, IsActive = input.IsActive, CreatedUtc = clock.GetUtcNow().UtcDateTime };
            db.Plants.Add(plant);
            await db.SaveChangesAsync();
            AccessService.InvalidateAll();
            await audit.WriteAsync(http.Audit(), AuditActions.PlantSaved, "plant", plant.Id.ToString(), plant.Id, input);
            return Results.Ok(new { plant.Id });
        }).RequirePermission(Permissions.OrganisationManage);

        g.MapPut("/plants/{id:guid}", async (Guid id, PlantInput input, HttpContext http, PlatformDbContext db, AuditService audit) =>
        {
            if (!(await http.ProfileAsync()).Has(Permissions.OrganisationManage, id)) return ModuleResults.NotFound();
            if (ValidatePlant(input) is { } invalid) return invalid;
            if (await db.Plants.FindAsync(id) is not { } plant) return ModuleResults.NotFound();
            plant.Name = input.Name.Trim();
            plant.TimeZone = input.TimeZone;
            plant.IsActive = input.IsActive;
            await db.SaveChangesAsync();
            AccessService.InvalidateAll();
            await audit.WriteAsync(http.Audit(), AuditActions.PlantSaved, "plant", id.ToString(), id, input);
            return Results.NoContent();
        }).RequirePermission(Permissions.OrganisationManage);

        g.MapPost("/plants/{plantId:guid}/sections", async (Guid plantId, SectionInput input, HttpContext http, PlatformDbContext db, AuditService audit) =>
        {
            if (!(await http.ProfileAsync()).Has(Permissions.OrganisationManage, plantId)) return ModuleResults.NotFound();
            var s = new Section { PlantId = plantId, Name = input.Name.Trim(), SortOrder = input.SortOrder };
            db.Sections.Add(s);
            await db.SaveChangesAsync();
            await audit.WriteAsync(http.Audit(), AuditActions.SectionSaved, "section", s.Id.ToString(), plantId, input);
            return Results.Ok(new { s.Id });
        }).RequirePermission(Permissions.OrganisationManage);

        g.MapPost("/plants/{plantId:guid}/lines", async (Guid plantId, LineInput input, HttpContext http, PlatformDbContext db, AuditService audit) =>
        {
            if (!(await http.ProfileAsync()).Has(Permissions.OrganisationManage, plantId)) return ModuleResults.NotFound();
            if (!await db.Sections.AnyAsync(s => s.Id == input.SectionId && s.PlantId == plantId)) return Invalid("sectionId", "Choose a section of this plant.");
            var l = new Line { SectionId = input.SectionId, Code = input.Code?.Trim() ?? "", Name = input.Name.Trim(), SortOrder = input.SortOrder };
            db.Lines.Add(l);
            await db.SaveChangesAsync();
            await audit.WriteAsync(http.Audit(), AuditActions.LineSaved, "line", l.Id.ToString(), plantId, input);
            return Results.Ok(new { l.Id });
        }).RequirePermission(Permissions.OrganisationManage);
    }

    private static IResult? ValidatePlant(PlantInput input)
    {
        try { TimeZoneInfo.FindSystemTimeZoneById(input.TimeZone); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        { return Invalid("timeZone", "Enter a valid time zone, for example Asia/Kolkata."); }
        return null;
    }

    // ------------------------------------------------------------------ audit

    private static void MapAudit(RouteGroupBuilder g)
    {
        g.MapGet("/audit", async (Guid? plantId, string? module, string? action, string? user, long? before, int? take, HttpContext http, PlatformDbContext db) =>
        {
            var profile = await http.ProfileAsync();
            var scope = profile.PlantsWith(Permissions.AuditView).ToList();
            var q = db.AuditEntries.AsNoTracking().AsQueryable();
            // Plant-scoped readers see their plants' entries; platform-wide entries (sign-ins, users) need Super Admin.
            if (!profile.IsSuperAdmin) q = q.Where(a => a.PlantId != null && scope.Contains(a.PlantId.Value));
            if (plantId is { } p) q = q.Where(a => a.PlantId == p);
            if (!string.IsNullOrWhiteSpace(module)) q = module == Permissions.ModuleKey ? q.Where(a => a.ModuleKey == null) : q.Where(a => a.ModuleKey == module);
            if (!string.IsNullOrWhiteSpace(action)) q = q.Where(a => a.Action.StartsWith(action));
            if (!string.IsNullOrWhiteSpace(user)) q = q.Where(a => a.UserName.Contains(user));
            if (before is { } b) q = q.Where(a => a.Id < b);
            var rows = await q.OrderByDescending(a => a.Id).Take(Math.Clamp(take ?? 100, 1, 500))
                .Select(a => new { a.Id, a.TimestampUtc, a.UserId, a.UserName, a.ModuleKey, a.Action, a.EntityType, a.EntityId, a.PlantId, a.Details, a.IpAddress, a.UserAgent, a.CorrelationId })
                .ToListAsync();
            return Results.Ok(rows);
        }).RequirePermission(Permissions.AuditView);

        g.MapGet("/audit/verify", async (HttpContext http, AuditService audit) =>
        {
            if (!(await http.ProfileAsync()).IsSuperAdmin) return Results.Problem(statusCode: 403, title: "Only a Super Admin can verify the whole chain.");
            var broken = await audit.VerifyChainAsync(http.RequestAborted);
            return Results.Ok(new { Intact = broken is null, FirstBrokenId = broken });
        }).RequirePermission(Permissions.AuditView);
    }
}
