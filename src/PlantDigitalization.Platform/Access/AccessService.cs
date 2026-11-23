using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PlantDigitalization.Platform.Data;

namespace PlantDigitalization.Platform.Access;

/// <summary>
/// Resolves a user's access profile. Cached briefly because every API call and
/// every SignalR connection asks; invalidated as soon as an admin changes the user.
/// </summary>
public sealed class AccessService(PlatformDbContext db, IMemoryCache cache)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);

    public static AccessProfile Build(
        Guid userId, string userName, IEnumerable<UserRoleAssignment> assignments, IEnumerable<Guid> activePlantIds)
    {
        var list = assignments.ToList();
        var isSuperAdmin = list.Any(a => a.RoleKey == Roles.SuperAdmin);
        var grants = new List<PlantGrant>();

        if (isSuperAdmin)
        {
            var all = new HashSet<string>(Permissions.All, StringComparer.Ordinal);
            grants.AddRange(activePlantIds.Select(id => new PlantGrant(id, new[] { Roles.SuperAdmin }, all, SeesAllMachines: true)));
        }
        else
        {
            var active = activePlantIds.ToHashSet();
            foreach (var group in list.Where(a => a.PlantId is not null && active.Contains(a.PlantId.Value)).GroupBy(a => a.PlantId!.Value))
            {
                var roles = group.Select(a => Roles.Find(a.RoleKey)).Where(r => r is not null).Select(r => r!).ToList();
                if (roles.Count == 0) continue;

                var permissions = roles.SelectMany(r => r.Permissions).ToHashSet(StringComparer.Ordinal);
                grants.Add(new PlantGrant(group.Key, roles.Select(r => r.Key).ToList(), permissions,
                    SeesAllMachines: roles.Any(r => r.SeesAllMachinesInScope)));
            }
        }

        return new AccessProfile(userId, userName, isSuperAdmin, grants);
    }

    public async Task<AccessProfile> GetAsync(Guid userId, CancellationToken ct = default)
    {
        if (cache.TryGetValue(Key(userId), out AccessProfile? cached) && cached is not null) return cached;

        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.IsActive)
            .Select(u => new { u.Id, u.UserName })
            .FirstOrDefaultAsync(ct);

        if (user is null) return AccessProfile.Anonymous;

        var assignments = await db.RoleAssignments.AsNoTracking().Where(a => a.UserId == userId).ToListAsync(ct);
        var plants = await db.Plants.AsNoTracking().Where(p => p.IsActive).Select(p => p.Id).ToListAsync(ct);

        var profile = Build(user.Id, user.UserName ?? "", assignments, plants);
        cache.Set(Key(userId), profile, CacheFor);
        return profile;
    }

    public void Invalidate(Guid userId) => cache.Remove(Key(userId));

    private static string Key(Guid userId) => $"access:{userId:N}";
}
