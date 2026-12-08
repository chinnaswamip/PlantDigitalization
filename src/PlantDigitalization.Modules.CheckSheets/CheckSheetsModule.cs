using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.CheckSheets.Data;
using PlantDigitalization.Modules.CheckSheets.Endpoints;
using PlantDigitalization.Modules.CheckSheets.Services;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.CheckSheets;

/// <summary>
/// Check Sheets: digital check sheets with approval, as approved by the customer (YKK_Plant_Portal-V-final).
/// Key "checksheets" is the API prefix (/api/checksheets), page prefix (/checksheets) and database schema.
/// </summary>
public sealed class CheckSheetsModule : IPortalModule
{
    public const string Key = "checksheets";

    public ModuleInfo Info { get; } = new(Key, "Check Sheets", "Digital check sheets: fill every shift, approve, monthly sheets and reports", "checklist", 20);

    public IReadOnlyList<PermissionInfo> Permissions => CheckSheetPermissions.All;

    public IReadOnlyList<string> ScopeTypes { get; } =
        new[] { Platform.Contracts.ScopeTypes.Plant, Platform.Contracts.ScopeTypes.Own, CheckSheetPermissions.DepartmentScope };

    public void AddServices(IServiceCollection services, IConfiguration config)
    {
        services.Configure<CheckSheetsOptions>(config.GetSection(CheckSheetsOptions.SectionName));
        services.AddDbContext<CheckSheetsDbContext>((sp, o) => sp.GetRequiredService<IModuleDatabase>().Configure(o, CheckSheetsDbContext.Schema));
        services.AddScoped<CheckSheetContext>();
        services.AddScoped<SubmissionService>();
        services.AddScoped<CheckSheetNotifier>();
        services.AddScoped<FormService>();
        services.AddScoped<ReminderJob>();
        services.AddHostedService<ReminderService>();
    }

    public void MapEndpoints(RouteGroupBuilder api) => CheckSheetEndpoints.Map(api);

    public async Task InitialiseAsync(IServiceProvider services, bool migrate, CancellationToken ct)
    {
        var db = services.GetRequiredService<CheckSheetsDbContext>();
        if (migrate) await db.Database.MigrateAsync(ct);
        await MasterData.SeedGlobalAsync(db, DateTime.UtcNow, ct);

        // Standard plant masters (VS Assembly, shifts, machines, items) for the plants named in configuration.
        var org = services.GetRequiredService<IOrganisationDirectory>();
        foreach (var code in services.GetRequiredService<IOptions<CheckSheetsOptions>>().Value.SeedPlants)
            if (await org.FindPlantByCodeAsync(code, ct) is { } plant)
                await MasterData.SeedPlantAsync(db, plant.Id, ct);
    }

    public async Task<IReadOnlyList<ScopeValue>> ScopeValuesAsync(string scopeType, IServiceProvider services, IReadOnlyCollection<Guid> plantIds, CancellationToken ct)
    {
        if (scopeType != CheckSheetPermissions.DepartmentScope) return Array.Empty<ScopeValue>();
        var db = services.GetRequiredService<CheckSheetsDbContext>();
        return await db.Departments.AsNoTracking().Where(d => plantIds.Contains(d.PlantId))
            .OrderBy(d => d.SortOrder).Select(d => new ScopeValue(d.Id.ToString(), d.Name, d.PlantId)).ToListAsync(ct);
    }
}

public sealed class CheckSheetsOptions
{
    public const string SectionName = "CheckSheets";

    /// <summary>Plant codes that get the standard masters (department, shifts, machines, items) when they have none.</summary>
    public List<string> SeedPlants { get; set; } = new();

    /// <summary>Send the daily "waiting for your approval" reminders from this process.</summary>
    public bool RunReminders { get; set; } = true;
}

/// <summary>
/// The module's permissions, matching the roles of the approved portal: operators fill (Entries.Create), managers
/// approve their team's sheets (Entries.Approve), admins see the dashboard and analytics and run Admin Settings.
/// Everyone with access sees the monthly sheets and reports of their scope.
/// </summary>
public static class CheckSheetPermissions
{
    public const string View = "checksheets.sheets.view";
    public const string Fill = "checksheets.entries.create";
    public const string Approve = "checksheets.entries.approve";
    public const string Dashboard = "checksheets.dashboard.view";
    public const string Settings = "checksheets.settings.manage";
    public const string Export = "checksheets.reports.export";
    /// <summary>Design forms (new forms, new versions, publish). Forms are shared by every plant.</summary>
    public const string FormDesign = "checksheets.forms.manage";

    /// <summary>Module scope type: departments of the plant.</summary>
    public const string DepartmentScope = "department";

    public static readonly IReadOnlyList<PermissionInfo> All = new[]
    {
        new PermissionInfo(View, "View check sheets & reports", "Monthly sheets, records, reports and photos in scope"),
        new PermissionInfo(Fill, "Fill check sheets", "Data entry for the check sheets mapped to the user; My Submissions"),
        new PermissionInfo(Approve, "Approve check sheets", "Approval inbox: approve or send back the team's check sheets"),
        new PermissionInfo(Dashboard, "Dashboard & analytics", "Dashboard and Analytical View"),
        new PermissionInfo(Settings, "Check sheet admin settings", "Users' shift, department and sheet mapping; shifts; departments; masters"),
        new PermissionInfo(Export, "Export & print", "Export reports to CSV / Excel and print or download sheets"),
        new PermissionInfo(FormDesign, "Design check sheet forms", "Create forms and new versions of forms, and publish them (applies to every plant)"),
    };
}
