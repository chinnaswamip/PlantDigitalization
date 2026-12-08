using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;

namespace PlantDigitalization.Platform.Portal;

/// <summary>The modules compiled into this host, as registered at start-up. Validated once, read everywhere.</summary>
public sealed partial class ModuleCatalog
{
    private readonly List<IPortalModule> _modules = new();

    public IReadOnlyList<IPortalModule> Modules => _modules;

    public IPortalModule? Find(string key) => _modules.FirstOrDefault(m => m.Info.Key == key);

    /// <summary>Checks the manifest: url-safe unique key, and every permission inside the module's namespace.</summary>
    public void Add(IPortalModule module)
    {
        var key = module.Info.Key;
        if (!KeyPattern().IsMatch(key) || key == Permissions.ModuleKey)
            throw new InvalidOperationException($"Module key '{key}' must be 2-32 lower-case letters, digits or '-', and not 'platform'.");
        if (_modules.Any(m => m.Info.Key == key))
            throw new InvalidOperationException($"Module '{key}' is registered twice.");
        foreach (var p in module.Permissions)
            if (!p.Key.StartsWith(key + ".", StringComparison.Ordinal))
                throw new InvalidOperationException($"Permission '{p.Key}' of module '{key}' must start with '{key}.'.");
        if (module.Permissions.Count == 0)
            throw new InvalidOperationException($"Module '{key}' declares no permissions, so nobody could be given access to it.");
        _modules.Add(module);
    }

    [GeneratedRegex("^[a-z][a-z0-9-]{1,31}$")]
    private static partial Regex KeyPattern();
}

/// <summary>
/// Writes the registered modules and their permissions (and the core's) to the database at start-up.
/// New modules arrive inactive, so nothing is exposed until an administrator activates them and grants
/// access; anything no longer in the code is marked uninstalled or retired, never deleted.
/// </summary>
public static class ModuleRegistrySync
{
    public static async Task<IReadOnlyList<string>> SyncAsync(PlatformDbContext db, ModuleCatalog catalog, TimeProvider clock,
        bool activateNewModules, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var added = new List<string>();

        var rows = await db.Modules.ToDictionaryAsync(m => m.Key, ct);
        foreach (var module in catalog.Modules)
        {
            var info = module.Info;
            if (!rows.TryGetValue(info.Key, out var row))
            {
                db.Modules.Add(new PortalModule
                {
                    Key = info.Key, DisplayName = info.DisplayName, Description = info.Description, Icon = info.Icon,
                    Route = info.Route, SortOrder = info.SortOrder, IsActive = activateNewModules, IsInstalled = true,
                    CreatedUtc = now, UpdatedUtc = now,
                });
                added.Add(info.Key);
            }
            else
            {
                // Display fields belong to the administrator once the row exists; only the route follows the code.
                row.Route = info.Route;
                if (!row.IsInstalled) { row.IsInstalled = true; row.UpdatedUtc = now; }
            }
        }
        foreach (var row in rows.Values.Where(r => r.IsInstalled && catalog.Find(r.Key) is null))
        {
            row.IsInstalled = false;
            row.UpdatedUtc = now;
        }

        var declared = Permissions.Core.Select(p => (Module: Permissions.ModuleKey, Permission: p))
            .Concat(catalog.Modules.SelectMany(m => m.Permissions.Select(p => (Module: m.Info.Key, Permission: p))))
            .ToList();
        var permissions = await db.PermissionDefinitions.ToDictionaryAsync(p => p.Key, ct);
        foreach (var (moduleKey, p) in declared)
        {
            if (!permissions.TryGetValue(p.Key, out var row))
                db.PermissionDefinitions.Add(new PermissionDefinition { Key = p.Key, ModuleKey = moduleKey, Name = p.Name, Description = p.Description });
            else
            {
                row.ModuleKey = moduleKey;
                row.Name = p.Name;
                row.Description = p.Description;
                row.IsRetired = false;
            }
        }
        var declaredKeys = declared.Select(d => d.Permission.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var row in permissions.Values.Where(p => !declaredKeys.Contains(p.Key)))
            row.IsRetired = true;

        await db.SaveChangesAsync(ct);
        AccessService.InvalidateAll();
        return added;
    }
}
