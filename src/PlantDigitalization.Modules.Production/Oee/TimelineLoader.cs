using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.MachineMonitoring.Reports;

namespace PlantDigitalization.Modules.Production.Oee;

/// <summary>
/// Builds each machine's running / stopped / idle / offline segments from the monitoring history, with
/// the same rules the Performance reports use, so OEE and the reports never disagree about run time.
/// </summary>
public sealed class TimelineLoader(MonitoringDbContext db, IOptions<MonitoringOptions> options)
{
    public async Task<Dictionary<Guid, List<ReportSegment>>> LoadAsync(IReadOnlyCollection<Guid> machineIds, DateTime startUtc, DateTime endUtc, DateTime clampUtc, CancellationToken ct)
    {
        var result = machineIds.ToDictionary(id => id, _ => new List<ReportSegment>());
        if (machineIds.Count == 0 || clampUtc <= startUtc) return result;
        var ids = machineIds.ToList();

        var events = await db.StatusEvents.AsNoTracking()
            .Where(e => ids.Contains(e.MachineId) && e.TimestampUtc >= startUtc && e.TimestampUtc < endUtc)
            .OrderBy(e => e.TimestampUtc).ToListAsync(ct);
        var lastBefore = await db.StatusEvents.AsNoTracking()
            .Where(e => ids.Contains(e.MachineId) && e.TimestampUtc < startUtc)
            .GroupBy(e => new { e.MachineId, e.LightColor })
            .Select(g => g.OrderByDescending(e => e.TimestampUtc).First())
            .ToListAsync(ct);
        var connectivity = await db.ConnectivityEvents.AsNoTracking()
            .Where(c => ids.Contains(c.MachineId) && c.TimestampUtc >= startUtc && c.TimestampUtc < endUtc)
            .OrderBy(c => c.TimestampUtc).ToListAsync(ct);
        var connectivityBefore = await db.ConnectivityEvents.AsNoTracking()
            .Where(c => ids.Contains(c.MachineId) && c.TimestampUtc < startUtc)
            .GroupBy(c => c.MachineId)
            .Select(g => g.OrderByDescending(c => c.TimestampUtc).First())
            .ToListAsync(ct);

        var eventsBy = events.ToLookup(e => e.MachineId);
        var connBy = connectivity.ToLookup(c => c.MachineId);
        foreach (var id in ids)
        {
            var report = DailyReportBuilder.Build(new ReportInput(
                id, 0, "", startUtc, endUtc, clampUtc,
                lastBefore.Where(e => e.MachineId == id).ToDictionary(e => e.LightColor, e => e.IsOn),
                eventsBy[id].ToList(), connectivityBefore.FirstOrDefault(c => c.MachineId == id), connBy[id].ToList(),
                options.Value.OfflineThreshold, null));
            result[id] = report.Segments;
        }
        return result;
    }
}
