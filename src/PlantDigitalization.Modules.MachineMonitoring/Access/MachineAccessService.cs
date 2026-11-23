using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Platform.Access;

namespace PlantDigitalization.Modules.MachineMonitoring.Access;

/// <summary>
/// Which machines a user may see for a given permission. Roles that see the
/// whole plant get every machine in it; operators get only their assigned machines.
/// Enforced on the server for every query and every live update.
/// </summary>
public sealed class MachineAccessService(MonitoringDbContext db)
{
    public async Task<List<Machine>> VisibleMachinesAsync(
        AccessProfile profile, string permission, Guid? plantId = null, bool includeInactive = false, CancellationToken ct = default)
    {
        var grants = profile.Plants
            .Where(g => g.Permissions.Contains(permission) && (plantId is null || g.PlantId == plantId))
            .ToList();
        if (grants.Count == 0) return new();

        var fullPlants = grants.Where(g => g.SeesAllMachines).Select(g => g.PlantId).ToList();
        var assignedPlants = grants.Where(g => !g.SeesAllMachines).Select(g => g.PlantId).ToList();
        var userId = profile.UserId;

        var query = db.Machines.AsNoTracking().Where(m =>
            fullPlants.Contains(m.PlantId) ||
            (assignedPlants.Contains(m.PlantId) && db.MachineAssignments.Any(a => a.UserId == userId && a.MachineId == m.Id)));

        if (!includeInactive) query = query.Where(m => m.IsActive);

        return await query.OrderBy(m => m.SortOrder).ThenBy(m => m.MachineNumber).ToListAsync(ct);
    }

    public async Task<HashSet<Guid>> VisibleMachineIdsAsync(AccessProfile profile, string permission, CancellationToken ct = default) =>
        (await VisibleMachinesAsync(profile, permission, ct: ct)).Select(m => m.Id).ToHashSet();
}
