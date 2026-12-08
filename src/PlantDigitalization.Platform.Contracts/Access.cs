namespace PlantDigitalization.Platform.Contracts;

/// <summary>
/// What one user may do: permissions per plant, and their data-scope rules. Built by the core from roles,
/// role permissions and data scopes; modules only read it.
/// </summary>
public sealed class AccessProfile
{
    public AccessProfile(Guid userId, string userName, bool isSuperAdmin, IReadOnlyList<PlantGrant> plants, IReadOnlyList<ScopeRule>? scopes = null)
    {
        UserId = userId;
        UserName = userName;
        IsSuperAdmin = isSuperAdmin;
        Plants = plants;
        Scopes = scopes ?? Array.Empty<ScopeRule>();
    }

    public Guid UserId { get; }
    public string UserName { get; }
    public bool IsSuperAdmin { get; }
    public bool IsAuthenticated => UserId != Guid.Empty;

    /// <summary>One entry per plant the user has any role in. A Super Admin gets every active plant.</summary>
    public IReadOnlyList<PlantGrant> Plants { get; }

    /// <summary>The user's data-scope rules, across modules.</summary>
    public IReadOnlyList<ScopeRule> Scopes { get; }

    public bool Has(string permission) => Plants.Any(p => p.Permissions.Contains(permission));

    public bool Has(string permission, Guid plantId) =>
        Plants.Any(p => p.PlantId == plantId && p.Permissions.Contains(permission));

    public IEnumerable<Guid> PlantsWith(string permission) =>
        Plants.Where(p => p.Permissions.Contains(permission)).Select(p => p.PlantId);

    public IReadOnlySet<string> AllPermissions =>
        Plants.SelectMany(p => p.Permissions).ToHashSet(StringComparer.Ordinal);

    public PlantGrant? For(Guid plantId) => Plants.FirstOrDefault(p => p.PlantId == plantId);

    /// <summary>Whether the user holds any permission of the module, in any plant.</summary>
    public bool HasModule(string moduleKey) => Plants.Any(p => p.Permissions.Any(x => PermissionModule(x) == moduleKey));

    /// <summary>
    /// The records this permission reaches: the plants where the user holds it, narrowed by the user's scope
    /// rules for the permission's module. Apply it inside queries with <see cref="DataScope.Apply{T}"/>.
    /// </summary>
    public DataScope ScopeFor(string permission)
    {
        var module = PermissionModule(permission);
        var grants = Plants.Where(p => p.Permissions.Contains(permission)).ToList();
        var plants = grants.Select(g => g.PlantId).ToHashSet();
        if (IsSuperAdmin) return new DataScope(UserId, plants, new HashSet<Guid>(), new Dictionary<string, IReadOnlySet<string>>());

        var restricted = grants.Where(g => g.ScopeRequiredModules.Contains(module)).Select(g => g.PlantId).ToHashSet();
        var rules = Scopes.Where(s => s.ModuleKey == module)
            .GroupBy(s => s.Type, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlySet<string>)g.Select(s => s.Value).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        return new DataScope(UserId, plants, restricted, rules);
    }

    /// <summary>"monitoring.floor.view" → "monitoring".</summary>
    public static string PermissionModule(string permission)
    {
        var dot = permission.IndexOf('.');
        return dot < 0 ? permission : permission[..dot];
    }

    public static AccessProfile Anonymous { get; } = new(Guid.Empty, "", false, Array.Empty<PlantGrant>());
}

/// <param name="ScopeRequiredModules">
/// Modules for which every role the user holds in this plant requires explicit scope rules (an operator who
/// sees only assigned machines). With no rules, such a user reaches nothing in that module and plant.
/// </param>
public sealed record PlantGrant(Guid PlantId, IReadOnlyList<string> RoleKeys, IReadOnlySet<string> Permissions, IReadOnlySet<string> ScopeRequiredModules);

/// <summary>One data-scope row: in module <paramref name="ModuleKey"/>, records of type/value. <c>own</c> has an empty value.</summary>
public sealed record ScopeRule(string ModuleKey, string Type, string Value);

/// <summary>The signed-in user's access for the current request. Modules ask this, never the core's tables.</summary>
public interface ICurrentAccess
{
    Task<AccessProfile> GetAsync(CancellationToken ct = default);
}
