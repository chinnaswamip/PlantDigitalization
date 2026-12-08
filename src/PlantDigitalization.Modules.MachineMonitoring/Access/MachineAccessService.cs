using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.MachineMonitoring.Access;

/// <summary>The module's permissions. Keys are unchanged from before the portal.</summary>
public static class MonitoringPermissions
{
    public const string ModuleKey = "monitoring";

    public const string FloorView = "monitoring.floor.view";
    public const string ReportsView = "monitoring.reports.view";
    public const string ReportsExport = "monitoring.reports.export";
    public const string HealthView = "monitoring.health.view";
    public const string LayoutsManage = "monitoring.layouts.manage";
    public const string MachinesManage = "monitoring.machines.manage";

    /// <summary>The module's own scope type: individual machines (an operator's machines).</summary>
    public const string MachineScope = "machine";

    public static readonly IReadOnlyList<PermissionInfo> All = new[]
    {
        new PermissionInfo(FloorView, "View live floor", "Live tower-lamp status of the machines in scope"),
        new PermissionInfo(ReportsView, "View reports", "Daily and period machine reports"),
        new PermissionInfo(ReportsExport, "Export reports", "Download reports as Excel or CSV"),
        new PermissionInfo(HealthView, "View controller health", "Heartbeats and connectivity of the controllers"),
        new PermissionInfo(LayoutsManage, "Manage floor layouts", "Create and change the floor boards"),
        new PermissionInfo(MachinesManage, "Manage machines", "Machines, their lamps and MQTT topics"),
    };
}

/// <summary>
/// Which machines a user may see for a given permission: the plants where they hold it, narrowed by their data
/// scope (plant, line or machine rules). Enforced on the server for every query and every live update.
/// </summary>
public sealed class MachineAccessService(MonitoringDbContext db)
{
    /// <summary>The "machine" scope rule: the machine's own id must be listed.</summary>
    public static readonly IReadOnlyDictionary<string, Func<IReadOnlySet<string>, Expression<Func<Machine, bool>>>> ModuleRules =
        new Dictionary<string, Func<IReadOnlySet<string>, Expression<Func<Machine, bool>>>>
        {
            [MonitoringPermissions.MachineScope] = values =>
            {
                var ids = values.Select(v => Guid.TryParse(v, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
                return m => ids.Contains(m.Id);
            },
        };

    public async Task<List<Machine>> VisibleMachinesAsync(
        AccessProfile profile, string permission, Guid? plantId = null, bool includeInactive = false, CancellationToken ct = default)
    {
        var scope = profile.ScopeFor(permission);
        var query = scope.Apply(db.Machines.AsNoTracking(), ModuleRules);
        if (plantId is { } p) query = query.Where(m => m.PlantId == p);
        if (!includeInactive) query = query.Where(m => m.IsActive);
        return await query.OrderBy(m => m.SortOrder).ThenBy(m => m.MachineNumber).ToListAsync(ct);
    }

    public async Task<HashSet<Guid>> VisibleMachineIdsAsync(AccessProfile profile, string permission, CancellationToken ct = default) =>
        (await VisibleMachinesAsync(profile, permission, ct: ct)).Select(m => m.Id).ToHashSet();
}
