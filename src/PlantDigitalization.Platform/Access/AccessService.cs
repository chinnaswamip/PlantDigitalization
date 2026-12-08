using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;

namespace PlantDigitalization.Platform.Access;

/// <summary>One role as held by a user, with what it gives.</summary>
public sealed record RoleGrant(string RoleKey, Guid? PlantId, bool IsGlobal, bool RequiresDataScope, IReadOnlyCollection<string> Permissions);

/// <summary>
/// Resolves a user's access profile from the database: roles (per plant or global), their permissions, and the
/// user's data-scope rules. Permissions of inactive modules and retired permissions are dropped, so switching a
/// module off closes its API at once. Cached briefly because every call asks; invalidated on every admin change.
/// </summary>
public sealed class AccessService(PlatformDbContext db, IMemoryCache cache)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);
    private static int _generation;

    /// <summary>
    /// Builds the profile. Pure, so the rules are unit-tested without a database.
    /// <list type="bullet">
    /// <item>Super Admin: every live permission in every active plant, no scope limits.</item>
    /// <item>A global role applies in every active plant; a plant role in its plant only.</item>
    /// <item>A module is scope-restricted in a plant when every role there that gives any of its permissions requires data scope.</item>
    /// </list>
    /// </summary>
    public static AccessProfile Build(Guid userId, string userName, IEnumerable<RoleGrant> roles, IEnumerable<Guid> activePlantIds,
        IReadOnlySet<string> livePermissions, IEnumerable<ScopeRule>? scopes = null)
    {
        var list = roles.ToList();
        var plants = activePlantIds.ToList();
        var isSuperAdmin = list.Any(r => r.RoleKey == Roles.SuperAdmin);

        if (isSuperAdmin)
        {
            var all = livePermissions.ToHashSet(StringComparer.Ordinal);
            return new AccessProfile(userId, userName, true,
                plants.Select(p => new PlantGrant(p, new[] { Roles.SuperAdmin }, all, new HashSet<string>())).ToList());
        }

        var grants = new List<PlantGrant>();
        var active = plants.ToHashSet();
        foreach (var plantId in plants)
        {
            var here = list.Where(r => r.IsGlobal || r.PlantId == plantId).ToList();
            if (here.Count == 0 || !active.Contains(plantId)) continue;

            var permissions = here.SelectMany(r => r.Permissions).Where(livePermissions.Contains).ToHashSet(StringComparer.Ordinal);
            if (permissions.Count == 0) continue;

            var restricted = permissions.Select(AccessProfile.PermissionModule).Distinct()
                .Where(module => here.Where(r => r.Permissions.Any(p => AccessProfile.PermissionModule(p) == module))
                                     .All(r => r.RequiresDataScope))
                .ToHashSet(StringComparer.Ordinal);

            grants.Add(new PlantGrant(plantId, here.Select(r => r.RoleKey).Distinct().ToList(), permissions, restricted));
        }

        return new AccessProfile(userId, userName, false, grants, scopes?.ToList());
    }

    public async Task<AccessProfile> GetAsync(Guid userId, CancellationToken ct = default)
    {
        var key = Key(userId);
        if (cache.TryGetValue(key, out AccessProfile? cached) && cached is not null) return cached;

        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.IsActive)
            .Select(u => new { u.Id, u.UserName })
            .FirstOrDefaultAsync(ct);
        if (user is null) return AccessProfile.Anonymous;

        var roles = await db.PortalUserRoles.AsNoTracking()
            .Where(ur => ur.UserId == userId && ur.Role!.IsActive)
            .Select(ur => new RoleGrant(ur.Role!.Key, ur.PlantId, ur.Role.IsGlobal, ur.Role.RequiresDataScope,
                ur.Role.Permissions.Select(p => p.PermissionKey).ToList()))
            .ToListAsync(ct);
        var plants = await db.Plants.AsNoTracking().Where(p => p.IsActive).Select(p => p.Id).ToListAsync(ct);
        var scopes = await db.UserDataScopes.AsNoTracking().Where(s => s.UserId == userId)
            .Select(s => new ScopeRule(s.ModuleKey, s.ScopeType, s.ScopeValue)).ToListAsync(ct);

        var profile = Build(user.Id, user.UserName ?? "", roles, plants, await LivePermissionsAsync(ct), scopes);
        cache.Set(key, profile, CacheFor);
        return profile;
    }

    /// <summary>Permissions that can currently be granted: not retired, and core or of an active, installed module.</summary>
    public async Task<IReadOnlySet<string>> LivePermissionsAsync(CancellationToken ct = default)
    {
        var key = $"access:live:{Volatile.Read(ref _generation)}";
        if (cache.TryGetValue(key, out IReadOnlySet<string>? cached) && cached is not null) return cached;

        var live = await db.PermissionDefinitions.AsNoTracking()
            .Where(p => !p.IsRetired && (p.ModuleKey == Permissions.ModuleKey ||
                db.Modules.Any(m => m.Key == p.ModuleKey && m.IsActive && m.IsInstalled)))
            .Select(p => p.Key).ToListAsync(ct);
        IReadOnlySet<string> set = live.ToHashSet(StringComparer.Ordinal);
        cache.Set(key, set, CacheFor);
        return set;
    }

    /// <summary>Session timeouts for the user: the strictest set on any role they hold, else the defaults.</summary>
    public async Task<(int IdleMinutes, int AbsoluteHours)> SessionLimitsAsync(Guid userId, int defaultIdleMinutes, int defaultAbsoluteHours, CancellationToken ct = default)
    {
        var limits = await db.PortalUserRoles.AsNoTracking()
            .Where(ur => ur.UserId == userId && ur.Role!.IsActive)
            .Select(ur => new { ur.Role!.IdleTimeoutMinutes, ur.Role.AbsoluteTimeoutHours })
            .ToListAsync(ct);
        var idle = limits.Where(l => l.IdleTimeoutMinutes is > 0).Select(l => l.IdleTimeoutMinutes!.Value).DefaultIfEmpty(defaultIdleMinutes).Min();
        var absolute = limits.Where(l => l.AbsoluteTimeoutHours is > 0).Select(l => l.AbsoluteTimeoutHours!.Value).DefaultIfEmpty(defaultAbsoluteHours).Min();
        return (idle, absolute);
    }

    public void Invalidate(Guid userId) => cache.Remove(Key(userId));

    /// <summary>After a role, permission or module change, which can touch many users at once.</summary>
    public static void InvalidateAll() => Interlocked.Increment(ref _generation);

    private static string Key(Guid userId) => $"access:{Volatile.Read(ref _generation)}:{userId:N}";
}
