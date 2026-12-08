using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PlantDigitalization.Modules.MachineMonitoring.Access;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Endpoints;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.MachineMonitoring;

/// <summary>Machine Monitoring's manifest for the portal: launcher entry, permissions, scope types, services and API.</summary>
public sealed class MonitoringPortalModule : IPortalModule
{
    public ModuleInfo Info { get; } = new(MonitoringPermissions.ModuleKey, "Machine Monitoring",
        "Live tower-lamp status, machine reports and controller health", "monitor", 10);

    public IReadOnlyList<PermissionInfo> Permissions => MonitoringPermissions.All;

    public IReadOnlyList<string> ScopeTypes { get; } =
        new[] { Platform.Contracts.ScopeTypes.Plant, Platform.Contracts.ScopeTypes.Line, MonitoringPermissions.MachineScope };

    public void AddServices(IServiceCollection services, IConfiguration config)
    {
        services.AddMachineMonitoringCore(config);
        services.AddMachineMonitoringApi();
    }

    public void MapEndpoints(RouteGroupBuilder api) => MonitoringEndpoints.Map(api);

    public async Task InitialiseAsync(IServiceProvider services, bool migrate, CancellationToken ct)
    {
        if (migrate) await services.GetRequiredService<MonitoringDbContext>().Database.MigrateAsync(ct);
    }

    public async Task<IReadOnlyList<ScopeValue>> ScopeValuesAsync(string scopeType, IServiceProvider services,
        IReadOnlyCollection<Guid> plantIds, CancellationToken ct)
    {
        if (scopeType != MonitoringPermissions.MachineScope) return Array.Empty<ScopeValue>();
        var db = services.GetRequiredService<MonitoringDbContext>();
        return await db.Machines.AsNoTracking().Where(m => plantIds.Contains(m.PlantId) && m.IsActive)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.MachineNumber)
            .Select(m => new ScopeValue(m.Id.ToString(), m.DisplayName, m.PlantId))
            .ToListAsync(ct);
    }
}
