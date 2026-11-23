using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.MachineMonitoring.Live;

namespace PlantDigitalization.Modules.MachineMonitoring.Health;

public sealed record MachineHealthRow(
    Guid MachineId, int MachineNumber, string DisplayName, IReadOnlyList<HealthLamp> Lamps, MachineStateMessage State,
    bool HeartbeatOverdue, long BeatsLastHour, int BeatsExpectedPerHour);

public sealed record HealthLamp(int Position, string Color, string Signal);

/// <summary>
/// Controller connectivity. Beats received against beats expected is the early
/// warning: a controller at 55 of 60 is dropping messages long before it is offline.
/// </summary>
public sealed class HealthService(MonitoringDbContext db, LiveStateCache live, IOptions<MonitoringOptions> options, TimeProvider clock)
{
    public async Task<List<MachineHealthRow>> BuildAsync(IReadOnlyList<Machine> machines, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var since = now.AddHours(-1);
        var ids = machines.Select(m => m.Id).ToList();

        var counts = await db.Heartbeats.AsNoTracking()
            .Where(h => ids.Contains(h.MachineId) && h.TimestampUtc >= since)
            .GroupBy(h => h.MachineId)
            .Select(g => new { g.Key, Count = g.LongCount() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var interval = options.Value.HeartbeatInterval;
        var expected = interval.TotalSeconds > 0 ? (int)(3600 / interval.TotalSeconds) : 0;

        return machines.Select(m =>
        {
            var state = live.Get(m.Id);
            var overdue = state.LastHeartbeatUtc is { } beat && now - beat > interval * 1.5;
            var lamps = m.Lamps.OrderBy(l => l.Position).Select(l => new HealthLamp(l.Position, l.Color, l.Signal)).ToList();
            return new MachineHealthRow(m.Id, m.MachineNumber, m.DisplayName, lamps, state, overdue, counts.GetValueOrDefault(m.Id), expected);
        }).ToList();
    }

    public Task<List<MachineHeartbeat>> RecentHeartbeatsAsync(Guid machineId, int limit, CancellationToken ct = default) =>
        db.Heartbeats.AsNoTracking().Where(h => h.MachineId == machineId)
            .OrderByDescending(h => h.TimestampUtc).Take(Math.Clamp(limit, 1, 200)).ToListAsync(ct);
}
