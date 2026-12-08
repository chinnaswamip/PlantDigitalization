using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace PlantDigitalization.Platform.Contracts;

/// <summary>How a module appears in the launcher. The administrator can later rename, reorder or deactivate it.</summary>
/// <param name="Key">Lower-case, url-safe, unique: "monitoring". Also the API prefix (/api/monitoring), page prefix (/monitoring) and database schema.</param>
/// <param name="Icon">A name from the web app's icon set (for example "monitor", "chart", "file", "box").</param>
public sealed record ModuleInfo(string Key, string DisplayName, string Description, string Icon, int SortOrder)
{
    public string Route => "/" + Key;
}

/// <summary>One action a module can authorise. The key must start with the module key: "monitoring.floor.view".</summary>
public sealed record PermissionInfo(string Key, string Name, string Description);

/// <summary>A choice offered when an administrator sets a user's data scope.</summary>
public sealed record ScopeValue(string Value, string Label, Guid? PlantId = null);

/// <summary>
/// The manifest of a module. The host registers each module with one line; the core then adds its services,
/// maps its endpoints under /api/&lt;key&gt; and records the module and its permissions in the database.
/// Nothing in login, launcher or access control changes when a module is added.
/// </summary>
public interface IPortalModule
{
    ModuleInfo Info { get; }

    IReadOnlyList<PermissionInfo> Permissions { get; }

    /// <summary>
    /// The data-scope types this module filters by. Core types (<see cref="ScopeTypes"/>) need nothing else;
    /// a module-defined type (for example "machine") also needs <see cref="ScopeValuesAsync"/>.
    /// </summary>
    IReadOnlyList<string> ScopeTypes { get; }

    void AddServices(IServiceCollection services, IConfiguration config);

    /// <summary>
    /// Maps the module's API. <paramref name="api"/> is already prefixed with /api/&lt;key&gt;, requires a signed-in
    /// user with access to this module, and every endpoint must still declare its permission
    /// (<c>RequirePermission</c>); a test fails for any endpoint that does not.
    /// </summary>
    void MapEndpoints(RouteGroupBuilder api);

    /// <summary>Applies the module's own migrations or start-up work.</summary>
    Task InitialiseAsync(IServiceProvider services, bool migrate, CancellationToken ct) => Task.CompletedTask;

    /// <summary>The values an administrator can choose for one of this module's own scope types.</summary>
    Task<IReadOnlyList<ScopeValue>> ScopeValuesAsync(
        string scopeType, IServiceProvider services, IReadOnlyCollection<Guid> plantIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ScopeValue>>(Array.Empty<ScopeValue>());
}

/// <summary>Scope types the core understands for every module.</summary>
public static class ScopeTypes
{
    public const string Plant = "plant";
    public const string Section = "section";
    public const string Line = "line";
    /// <summary>Only records the user created. Has no value.</summary>
    public const string Own = "own";

    public static readonly IReadOnlySet<string> Core = new HashSet<string>(StringComparer.Ordinal) { Plant, Section, Line, Own };
}
