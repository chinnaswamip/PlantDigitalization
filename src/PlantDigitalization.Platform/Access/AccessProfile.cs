namespace PlantDigitalization.Platform.Access;

/// <summary>What one user may do, resolved from their role assignments.</summary>
public sealed class AccessProfile
{
    public AccessProfile(Guid userId, string userName, bool isSuperAdmin, IReadOnlyList<PlantGrant> plants)
    {
        UserId = userId;
        UserName = userName;
        IsSuperAdmin = isSuperAdmin;
        Plants = plants;
    }

    public Guid UserId { get; }
    public string UserName { get; }
    public bool IsSuperAdmin { get; }

    /// <summary>One entry per plant the user has any role in. Super Admin gets every active plant.</summary>
    public IReadOnlyList<PlantGrant> Plants { get; }

    public bool Has(string permission) => Plants.Any(p => p.Permissions.Contains(permission));

    public bool Has(string permission, Guid plantId) =>
        Plants.Any(p => p.PlantId == plantId && p.Permissions.Contains(permission));

    public IEnumerable<Guid> PlantsWith(string permission) =>
        Plants.Where(p => p.Permissions.Contains(permission)).Select(p => p.PlantId);

    public IReadOnlySet<string> AllPermissions =>
        Plants.SelectMany(p => p.Permissions).ToHashSet(StringComparer.Ordinal);

    public PlantGrant? For(Guid plantId) => Plants.FirstOrDefault(p => p.PlantId == plantId);

    public static AccessProfile Anonymous { get; } = new(Guid.Empty, "", false, Array.Empty<PlantGrant>());
}

/// <param name="SeesAllMachines">
/// True when any role held in this plant sees every machine. False means the
/// user only sees machines explicitly assigned to them (operators).
/// </param>
public sealed record PlantGrant(Guid PlantId, IReadOnlyList<string> RoleKeys, IReadOnlySet<string> Permissions, bool SeesAllMachines);
