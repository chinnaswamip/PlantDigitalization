using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.MachineMonitoring.Live;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.MachineMonitoring.Reports;

/// <summary>Loads history from the database and builds the plant's report for a period and a set of machines.</summary>
public sealed class ReportService(MonitoringDbContext db, IOptions<MonitoringOptions> options, LiveStateCache live, TimeProvider clock)
{
    /// <summary>The longest period one report covers.</summary>
    public const int MaxDays = 92;

    /// <summary>The plant's local calendar day, as UTC instants. 23 or 25 hours long on a DST changeover, which is correct.</summary>
    public static (DateTime Start, DateTime End) Window(DateOnly date, TimeZoneInfo tz)
    {
        var start = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), tz);
        var end = TimeZoneInfo.ConvertTimeToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue), tz);
        return (start, end);
    }

    public static DateOnly Today(TimeZoneInfo tz, DateTime utcNow) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, tz));

    /// <summary>
    /// The period from <paramref name="from"/> to <paramref name="to"/>, both inclusive, compared with the
    /// period of the same length just before it. When the period runs to today, the comparison stops at the
    /// same time of day: half a shift beside a whole one makes every trend look like a collapse.
    /// </summary>
    public async Task<PeriodReport> BuildPeriodAsync(
        PlantInfo plant, IReadOnlyList<Machine> machines, IReadOnlyList<PeriodLayout> layouts,
        DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var tz = plant.ResolveTimeZone();
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var isLive = to == Today(tz, nowUtc);
        var dayCount = to.DayNumber - from.DayNumber + 1;

        var current = Days(from, dayCount, tz);
        var lastEnd = current[^1].End;
        var clamp = isLive && nowUtc < lastEnd ? nowUtc : lastEnd;

        var previousFrom = from.AddDays(-dayCount);
        var previous = Days(previousFrom, dayCount, tz);
        var previousClamp = isLive ? previous[^1].Start + (clamp - current[^1].Start) : previous[^1].End;
        if (previousClamp > previous[^1].End) previousClamp = previous[^1].End;

        var days = await LoadAsync(machines, current, clamp, isLive, ct);
        var previousDays = await LoadAsync(machines, previous, previousClamp, liveStatus: false, ct);

        // Each machine is labelled with the boards it stands on, in board order.
        var info = machines.Select(m => new PeriodMachine(m.Id, m.MachineNumber, m.DisplayName,
            layouts.Where(l => l.MachineIds.Contains(m.Id)).Select(l => l.Name).ToList())).ToList();

        return PeriodReportBuilder.Build(from, to, previousFrom, from.AddDays(-1), tz, plant.TimeZone, isLive, clamp,
            info, layouts, days, previousDays,
            isLive ? machines.ToDictionary(m => m.Id, m => live.StatusOf(m.Id)) : null);
    }

    private static List<(DateOnly Date, DateTime Start, DateTime End)> Days(DateOnly from, int count, TimeZoneInfo tz) =>
        Enumerable.Range(0, count).Select(i =>
        {
            var d = from.AddDays(i);
            var (s, e) = Window(d, tz);
            return (d, s, e);
        }).ToList();

    private async Task<Dictionary<Guid, List<MachineDayInput>>> LoadAsync(
        IReadOnlyList<Machine> machines, List<(DateOnly Date, DateTime Start, DateTime End)> days,
        DateTime lastClamp, bool liveStatus, CancellationToken ct)
    {
        var ids = machines.Select(m => m.Id).ToList();
        var start = days[0].Start;
        var end = days[^1].End;

        // The whole period in four queries; each day is then built in memory with the
        // lamp and connectivity state carried over from the day before.
        var events = await db.StatusEvents.AsNoTracking()
            .Where(e => ids.Contains(e.MachineId) && e.TimestampUtc >= start && e.TimestampUtc < end)
            .OrderBy(e => e.TimestampUtc).ToListAsync(ct);

        var lastBefore = await db.StatusEvents.AsNoTracking()
            .Where(e => ids.Contains(e.MachineId) && e.TimestampUtc < start)
            .GroupBy(e => new { e.MachineId, e.LightColor })
            .Select(g => g.OrderByDescending(e => e.TimestampUtc).First())
            .ToListAsync(ct);

        var connectivity = await db.ConnectivityEvents.AsNoTracking()
            .Where(c => ids.Contains(c.MachineId) && c.TimestampUtc >= start && c.TimestampUtc < end)
            .OrderBy(c => c.TimestampUtc).ToListAsync(ct);

        var connectivityBefore = await db.ConnectivityEvents.AsNoTracking()
            .Where(c => ids.Contains(c.MachineId) && c.TimestampUtc < start)
            .GroupBy(c => c.MachineId)
            .Select(g => g.OrderByDescending(c => c.TimestampUtc).First())
            .ToListAsync(ct);

        var eventsBy = events.ToLookup(e => e.MachineId);
        var connectivityBy = connectivity.ToLookup(c => c.MachineId);
        var threshold = options.Value.OfflineThreshold;
        var result = new Dictionary<Guid, List<MachineDayInput>>();

        foreach (var m in machines)
        {
            var lamps = lastBefore.Where(e => e.MachineId == m.Id).ToDictionary(e => e.LightColor, e => e.IsOn);
            var connBefore = connectivityBefore.FirstOrDefault(c => c.MachineId == m.Id);
            var machineEvents = eventsBy[m.Id].ToList();
            var machineConn = connectivityBy[m.Id].ToList();
            var list = new List<MachineDayInput>(days.Count);

            for (var i = 0; i < days.Count; i++)
            {
                var (date, dayStart, dayEnd) = days[i];
                var last = i == days.Count - 1;
                var dayClamp = last ? lastClamp : dayEnd;
                var dayEvents = machineEvents.Where(e => e.TimestampUtc >= dayStart && e.TimestampUtc < dayEnd).ToList();
                var dayConn = machineConn.Where(c => c.TimestampUtc >= dayStart && c.TimestampUtc < dayEnd).ToList();

                var report = DailyReportBuilder.Build(new ReportInput(
                    m.Id, m.MachineNumber, m.DisplayName, dayStart, dayEnd, dayClamp,
                    new Dictionary<string, bool>(lamps), dayEvents, connBefore, dayConn, threshold,
                    last && liveStatus ? live.StatusOf(m.Id) : null));
                list.Add(new MachineDayInput(date, dayStart, dayClamp, report));

                foreach (var e in dayEvents) lamps[e.LightColor] = e.IsOn;
                if (dayConn.Count > 0) connBefore = dayConn[^1];
            }
            result[m.Id] = list;
        }
        return result;
    }
}
