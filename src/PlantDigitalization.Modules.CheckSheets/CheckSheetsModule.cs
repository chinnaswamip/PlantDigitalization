using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PlantDigitalization.Modules.CheckSheets.Data;
using PlantDigitalization.Modules.CheckSheets.Endpoints;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.CheckSheets;

/// <summary>
/// Check Sheets: the module's manifest. Key "checksheets" is also its API prefix (/api/checksheets), page prefix
/// (/checksheets) and database schema. The permission list below is a starting point; it is settled with the
/// requirements (docs/modules/checksheets.md) before features are built.
/// </summary>
public sealed class CheckSheetsModule : IPortalModule
{
    public const string Key = "checksheets";

    public ModuleInfo Info { get; } = new(Key, "Check Sheets", "Digital check sheets: fill on the floor, review and report", "clipboard", 20);

    public IReadOnlyList<PermissionInfo> Permissions => CheckSheetPermissions.All;

    public IReadOnlyList<string> ScopeTypes { get; } =
        new[] { Platform.Contracts.ScopeTypes.Plant, Platform.Contracts.ScopeTypes.Section, Platform.Contracts.ScopeTypes.Line, Platform.Contracts.ScopeTypes.Own };

    public void AddServices(IServiceCollection services, IConfiguration config) =>
        services.AddDbContext<CheckSheetsDbContext>((sp, o) => sp.GetRequiredService<IModuleDatabase>().Configure(o, CheckSheetsDbContext.Schema));

    public void MapEndpoints(RouteGroupBuilder api) => CheckSheetEndpoints.Map(api);

    public async Task InitialiseAsync(IServiceProvider services, bool migrate, CancellationToken ct)
    {
        var db = services.GetRequiredService<CheckSheetsDbContext>();
        // Nothing to apply until the first feature brings its tables (and its first migration).
        if (migrate && db.Database.GetMigrations().Any()) await db.Database.MigrateAsync(ct);
    }
}

/// <summary>The module's permissions. Keys never change once released; names and descriptions may.</summary>
public static class CheckSheetPermissions
{
    public const string View = "checksheets.sheets.view";
    public const string Fill = "checksheets.sheets.fill";
    public const string Review = "checksheets.sheets.review";
    public const string TemplatesManage = "checksheets.templates.manage";
    public const string ReportsExport = "checksheets.reports.export";

    public static readonly IReadOnlyList<PermissionInfo> All = new[]
    {
        new PermissionInfo(View, "View check sheets", "See filled check sheets and their results in scope"),
        new PermissionInfo(Fill, "Fill check sheets", "Fill in the check sheets due for their lines or machines"),
        new PermissionInfo(Review, "Review check sheets", "Review and approve filled sheets of other people"),
        new PermissionInfo(TemplatesManage, "Manage templates", "Create and change check sheet templates and their items"),
        new PermissionInfo(ReportsExport, "Export reports", "Download check sheet reports"),
    };
}
