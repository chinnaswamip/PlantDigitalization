using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;

namespace PlantDigitalization.Platform.Portal;

public sealed record LauncherModule(string Key, string DisplayName, string Description, string Icon, string Route, int SortOrder);

/// <summary>Where the user goes after sign-in, and what the launcher shows.</summary>
public sealed record Landing(string Kind, string Route)
{
    public const string NoModules = "no-modules";
    public const string Module = "module";
    public const string Home = "home";
}

/// <summary>The launcher, computed on the server from the user's permissions; the client is never trusted with it.</summary>
public sealed class PortalService(PlatformDbContext db, IMemoryCache cache)
{
    /// <summary>Active, installed modules in launcher order. Cached briefly; the registry rarely changes.</summary>
    public async Task<IReadOnlyList<LauncherModule>> ActiveModulesAsync(CancellationToken ct = default)
    {
        const string key = "portal:modules";
        if (cache.TryGetValue(key, out IReadOnlyList<LauncherModule>? cached) && cached is not null) return cached;
        var list = await db.Modules.AsNoTracking().Where(m => m.IsActive && m.IsInstalled)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.DisplayName)
            .Select(m => new LauncherModule(m.Key, m.DisplayName, m.Description, m.Icon, m.Route, m.SortOrder))
            .ToListAsync(ct);
        cache.Set(key, (IReadOnlyList<LauncherModule>)list, TimeSpan.FromSeconds(30));
        return list;
    }

    public void InvalidateModules() => cache.Remove("portal:modules");

    /// <summary>The modules this user may open: active ones in which they hold at least one permission.</summary>
    public static IReadOnlyList<LauncherModule> ModulesFor(AccessProfile profile, IEnumerable<LauncherModule> active) =>
        active.Where(m => profile.HasModule(m.Key)).ToList();

    /// <summary>
    /// No modules: the "no modules assigned" page. Exactly one: straight into it. Otherwise Home.
    /// Administration does not count as a module here; an administrator with no modules still sees the page,
    /// which links to Administration.
    /// </summary>
    public static Landing LandingFor(IReadOnlyList<LauncherModule> modules) => modules.Count switch
    {
        0 => new Landing(Landing.NoModules, "/no-modules"),
        1 => new Landing(Landing.Module, modules[0].Route),
        _ => new Landing(Landing.Home, "/"),
    };

    /// <summary>
    /// The post-login target, if it is safe: a local path ("/x", not "//x" or "/\x"), no scheme, no control
    /// characters, and either Home, a core page, or under a module the user may open. Anything else is dropped.
    /// </summary>
    public static string? SafeReturnUrl(string? returnUrl, IReadOnlyList<LauncherModule> modules, bool canAdminister)
    {
        if (string.IsNullOrWhiteSpace(returnUrl) || returnUrl.Length > 512) return null;
        if (returnUrl[0] != '/' || returnUrl.StartsWith("//", StringComparison.Ordinal) || returnUrl.StartsWith("/\\", StringComparison.Ordinal)) return null;
        if (returnUrl.Any(c => char.IsControl(c) || c == '\\') || returnUrl.Contains("://", StringComparison.Ordinal)) return null;

        var path = returnUrl.Split('?', '#')[0];
        if (path == "/" || path == "/profile") return returnUrl;
        if (canAdminister && (path == "/admin" || path.StartsWith("/admin/", StringComparison.Ordinal))) return returnUrl;
        return modules.Any(m => path == m.Route || path.StartsWith(m.Route + "/", StringComparison.Ordinal)) ? returnUrl : null;
    }

    /// <summary>True when the user holds any core administration permission.</summary>
    public static bool CanAdminister(AccessProfile profile) =>
        profile.IsSuperAdmin || profile.AllPermissions.Any(p => AccessProfile.PermissionModule(p) == Permissions.ModuleKey);
}
