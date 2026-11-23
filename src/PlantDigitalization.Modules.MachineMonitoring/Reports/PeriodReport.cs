using System.Text.Json.Serialization;

namespace PlantDigitalization.Modules.MachineMonitoring.Reports;

/// <summary>One machine on one plant day, as built by <see cref="DailyReportBuilder"/>.</summary>
public sealed record MachineDayInput(DateOnly Date, DateTime StartUtc, DateTime EndUtc, MachineDailyReport Report);

/// <summary>A machine and the boards it stands on.</summary>
public sealed record PeriodMachine(Guid Id, int MachineNumber, string DisplayName, IReadOnlyList<string> Layouts);

public sealed record PeriodLayout(Guid Id, string Name, IReadOnlySet<Guid> MachineIds);

/// <summary>One stop, from the stop signal coming on to it going off. A stop running over midnight is one stop.</summary>
public sealed class StopPeriod
{
    public Guid MachineId { get; init; }
    public string DisplayName { get; init; } = "";
    public DateTime StartUtc { get; init; }
    public DateTime EndUtc { get; init; }
    /// <summary>Already stopped when the period began; it started earlier than <see cref="StartUtc"/>.</summary>
    public bool StartedBefore { get; init; }
    /// <summary>Still stopped at the end of a period that runs to now.</summary>
    public bool Ongoing { get; init; }
    public double Minutes => Math.Round((EndUtc - StartUtc).TotalMinutes, 1);
}

/// <summary>Stops grouped by how long they lasted: many short stops and a few long ones call for different fixes.</summary>
public sealed class StopBucket
{
    public string Key { get; init; } = "";
    public double FromMinutes { get; init; }
    public double? ToMinutes { get; init; }
    public int Count { get; set; }
    public double Minutes { get; set; }
}

public sealed class MachineDay
{
    public DateOnly Date { get; init; }
    public bool DidWork { get; init; }
    public bool HasConnectivityData { get; init; }
    public double RunningHours { get; init; }
    public double StoppedHours { get; init; }
    public double IdleHours { get; init; }
    public double OfflineHours { get; init; }
    public int Stops { get; init; }
    public double UptimePercent { get; init; }
    public DateTime? FirstRunUtc { get; init; }
    public DateTime? LastRunUtc { get; init; }
}

/// <summary>Figures shared by a machine, a board and the whole selection.</summary>
public class PeriodFigures
{
    public double RunningHours { get; set; }
    public double StoppedHours { get; set; }
    public double IdleHours { get; set; }
    public double OfflineHours { get; set; }
    public int Stops { get; set; }
    public int Starts { get; set; }
    /// <summary>Stops shorter than <see cref="PeriodReportBuilder.ShortStopMinutes"/>.</summary>
    public int ShortStops { get; set; }
    public double ShortStopHours { get; set; }
    /// <summary>Of the time watched working, the share spent running.</summary>
    public double UptimePercent { get; set; }
    /// <summary>Mean running time between stops (MTBF). Null when it never stopped.</summary>
    public double? MtbfMinutes { get; set; }
    /// <summary>Mean stop length, the time to get going again (MTTR). Null when it never stopped.</summary>
    public double? MttrMinutes { get; set; }
    /// <summary>Of the elapsed time, the share the controller was reporting. Null before connectivity was recorded.</summary>
    public double? MonitoredPercent { get; set; }
    public int Dropouts { get; set; }
}

public sealed class MachinePeriod : PeriodFigures
{
    public Guid MachineId { get; init; }
    public int MachineNumber { get; init; }
    public string DisplayName { get; init; } = "";
    public IReadOnlyList<string> Layouts { get; init; } = [];
    public string CurrentStatus { get; set; } = "offline";
    public int DaysWorked { get; set; }
    public double LongestStopMinutes { get; set; }
    /// <summary>Average plant-local time of day the machine first ran, in minutes after midnight, over the days it worked.</summary>
    public double? AvgFirstRunMinutes { get; set; }
    public double? AvgLastRunMinutes { get; set; }
    public double? PreviousUptimePercent { get; set; }
    public double? PreviousStoppedHours { get; set; }
    public int? PreviousStops { get; set; }
    public List<MachineDay> Days { get; init; } = new();
    /// <summary>The whole period's segments, for the timeline. Only sent for a single day.</summary>
    public List<ReportSegment>? Segments { get; set; }
}

public sealed class PeriodSummary : PeriodFigures
{
    public int MachineCount { get; set; }
    public int MachinesWorked { get; set; }
    public int MachineDaysWorked { get; set; }
    public double? AvgFirstRunMinutes { get; set; }
}

public sealed class LayoutFigures : PeriodFigures
{
    public Guid LayoutId { get; init; }
    public string Name { get; init; } = "";
    public int MachineCount { get; init; }
}

public sealed class PeriodDay
{
    public DateOnly Date { get; init; }
    public double RunningHours { get; set; }
    public double StoppedHours { get; set; }
    public int Stops { get; set; }
    public int MachinesWorked { get; set; }
    public double UptimePercent { get; set; }
    /// <summary>Machine-minutes in each plant-local hour of the day, 0 to 23.</summary>
    public double[] HourRunning { get; init; } = new double[24];
    public double[] HourStopped { get; init; } = new double[24];
    public double[] HourIdle { get; init; } = new double[24];
    public double[] HourOffline { get; init; } = new double[24];
}

public sealed class PeriodReport
{
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public DateOnly PreviousFrom { get; init; }
    public DateOnly PreviousTo { get; init; }
    public string TimeZone { get; init; } = "";
    public int DayCount { get; init; }
    /// <summary>The period runs to now; the last day is still being written.</summary>
    public bool IsLive { get; init; }
    public DateTime WindowStartUtc { get; init; }
    public DateTime WindowEndUtc { get; init; }
    public DateTime ClampUtc { get; init; }
    public PeriodSummary Summary { get; init; } = new();
    public PeriodSummary Previous { get; init; } = new();
    public List<MachinePeriod> Machines { get; init; } = new();
    public List<PeriodDay> Days { get; init; } = new();
    public List<LayoutFigures> Layouts { get; init; } = new();
    public List<StopBucket> StopProfile { get; init; } = new();
    public List<StopPeriod> LongestStops { get; init; } = new();
    /// <summary>Every stop in the period, for the export's stop log.</summary>
    [JsonIgnore] public List<StopPeriod> AllStops { get; init; } = new();
}

/// <summary>
/// Rolls daily machine reports up into a period. Pure, so every rule is unit-tested:
/// segments are joined across midnight before stops are counted, so a stop that runs
/// over a day boundary is one stop of its full length, and the figures for a day,
/// a machine, a board and the selection all add up from the same stops.
/// </summary>
public static class PeriodReportBuilder
{
    public const double ShortStopMinutes = 5;
    public const int LongestStopCount = 10;

    private static readonly (string Key, double From, double? To)[] Bands =
    [
        ("lt5", 0, 5), ("5to15", 5, 15), ("15to30", 15, 30), ("30to60", 30, 60), ("60to120", 60, 120), ("gt120", 120, null),
    ];

    public static PeriodReport Build(
        DateOnly from, DateOnly to, DateOnly previousFrom, DateOnly previousTo, TimeZoneInfo tz, string timeZoneId,
        bool isLive, DateTime clampUtc,
        IReadOnlyList<PeriodMachine> machines, IReadOnlyList<PeriodLayout> layouts,
        IReadOnlyDictionary<Guid, List<MachineDayInput>> days,
        IReadOnlyDictionary<Guid, List<MachineDayInput>> previousDays,
        IReadOnlyDictionary<Guid, string>? liveStatus = null)
    {
        var dayCount = to.DayNumber - from.DayNumber + 1;
        var periods = new List<MachinePeriod>();
        var allStops = new List<StopPeriod>();

        var previousPeriods = machines
            .Where(m => previousDays.TryGetValue(m.Id, out var prev) && prev.Count > 0)
            .Select(m => Machine(m, previousDays[m.Id], tz, false, previousDays[m.Id][^1].EndUtc, null))
            .ToDictionary(x => x.Period.MachineId);

        foreach (var m in machines)
        {
            var list = days.GetValueOrDefault(m.Id) ?? [];
            var (period, stops) = Machine(m, list, tz, isLive, clampUtc, liveStatus?.GetValueOrDefault(m.Id));
            if (dayCount == 1) period.Segments = Merge(list.SelectMany(d => d.Report.Segments));

            if (previousPeriods.TryGetValue(m.Id, out var prev))
            {
                var p = prev.Period;
                period.PreviousUptimePercent = p.RunningHours + p.StoppedHours > 0 ? p.UptimePercent : null;
                period.PreviousStoppedHours = p.StoppedHours;
                period.PreviousStops = p.Stops;
            }
            periods.Add(period);
            allStops.AddRange(stops);
        }

        var firstDays = days.Values.Where(l => l.Count > 0).Select(l => l[0]).FirstOrDefault();
        var lastDays = days.Values.Where(l => l.Count > 0).Select(l => l[^1]).FirstOrDefault();

        return new PeriodReport
        {
            From = from, To = to, PreviousFrom = previousFrom, PreviousTo = previousTo,
            TimeZone = timeZoneId, DayCount = dayCount, IsLive = isLive, ClampUtc = clampUtc,
            WindowStartUtc = firstDays?.StartUtc ?? default, WindowEndUtc = lastDays?.EndUtc ?? default,
            Machines = periods,
            Summary = Summarise(periods, allStops, days.Values.SelectMany(l => l), tz),
            Previous = Summarise(previousPeriods.Values.Select(x => x.Period).ToList(), previousPeriods.Values.SelectMany(x => x.Stops).ToList(),
                previousDays.Values.SelectMany(l => l), tz),
            Days = Daily(from, dayCount, days, periods, tz),
            Layouts = layouts
                .Select(l => (Layout: l, Members: periods.Where(p => l.MachineIds.Contains(p.MachineId)).ToList()))
                .Where(x => x.Members.Count > 0)
                .Select(x => Fill(new LayoutFigures { LayoutId = x.Layout.Id, Name = x.Layout.Name, MachineCount = x.Members.Count },
                    x.Members, allStops.Where(s => x.Layout.MachineIds.Contains(s.MachineId)).ToList()))
                .ToList(),
            StopProfile = Profile(allStops),
            LongestStops = allStops.OrderByDescending(s => s.EndUtc - s.StartUtc).Take(LongestStopCount).ToList(),
            AllStops = allStops.OrderBy(s => s.StartUtc).ToList(),
        };
    }

    /// <summary>Joins touching segments of the same kind, so midnight does not cut a stop or a run in two.</summary>
    public static List<ReportSegment> Merge(IEnumerable<ReportSegment> segments)
    {
        var merged = new List<ReportSegment>();
        foreach (var s in segments.OrderBy(s => s.StartUtc))
        {
            if (s.EndUtc <= s.StartUtc) continue;
            if (merged.Count > 0 && merged[^1].Kind == s.Kind && merged[^1].EndUtc == s.StartUtc) merged[^1].EndUtc = s.EndUtc;
            else merged.Add(new ReportSegment { StartUtc = s.StartUtc, EndUtc = s.EndUtc, Kind = s.Kind });
        }
        return merged;
    }

    public static List<StopBucket> Profile(IEnumerable<StopPeriod> stops)
    {
        var buckets = Bands.Select(b => new StopBucket { Key = b.Key, FromMinutes = b.From, ToMinutes = b.To }).ToList();
        foreach (var s in stops)
        {
            var minutes = (s.EndUtc - s.StartUtc).TotalMinutes;
            var bucket = buckets.First(b => b.ToMinutes is null || minutes < b.ToMinutes);
            bucket.Count++;
            bucket.Minutes += minutes;
        }
        foreach (var b in buckets) b.Minutes = Math.Round(b.Minutes, 1);
        return buckets;
    }

    private static (MachinePeriod Period, List<StopPeriod> Stops) Machine(
        PeriodMachine m, List<MachineDayInput> days, TimeZoneInfo tz, bool isLive, DateTime clampUtc, string? liveStatus)
    {
        var period = new MachinePeriod { MachineId = m.Id, MachineNumber = m.MachineNumber, DisplayName = m.DisplayName, Layouts = m.Layouts };
        var merged = Merge(days.SelectMany(d => d.Report.Segments));
        var currentStatus = liveStatus ?? (days.Count > 0 ? days[^1].Report.CurrentStatus : "offline");

        var stops = merged.Where(s => s.Kind == ReportSegment.Stopped).Select(s => new StopPeriod
        {
            MachineId = m.Id, DisplayName = m.DisplayName, StartUtc = s.StartUtc, EndUtc = s.EndUtc,
            StartedBefore = days.Count > 0 && s.StartUtc == days[0].StartUtc,
            Ongoing = isLive && s.EndUtc >= clampUtc && currentStatus == Domain.MachineStatuses.Stopped,
        }).ToList();

        foreach (var d in days)
        {
            var segs = d.Report.Segments;
            var running = Hours(segs, ReportSegment.Running);
            var stopped = Hours(segs, ReportSegment.Stopped);
            var runs = segs.Where(s => s.Kind == ReportSegment.Running).ToList();
            period.Days.Add(new MachineDay
            {
                Date = d.Date,
                DidWork = d.Report.DidWork,
                HasConnectivityData = d.Report.HasConnectivityData,
                RunningHours = Math.Round(running, 2),
                StoppedHours = Math.Round(stopped, 2),
                IdleHours = Math.Round(Hours(segs, ReportSegment.Idle), 2),
                OfflineHours = Math.Round(Hours(segs, ReportSegment.Offline), 2),
                // A stop belongs to the day it began on.
                Stops = stops.Count(s => s.StartUtc >= d.StartUtc && s.StartUtc < d.EndUtc),
                UptimePercent = Uptime(running, stopped),
                FirstRunUtc = runs.Count > 0 ? runs[0].StartUtc : null,
                LastRunUtc = runs.Count > 0 ? runs[^1].EndUtc : null,
            });
        }

        Fill(period, merged, stops, days);
        period.CurrentStatus = currentStatus;
        period.DaysWorked = period.Days.Count(d => d.DidWork);
        period.LongestStopMinutes = stops.Count > 0 ? Math.Round(stops.Max(s => s.Minutes)) : 0;
        period.AvgFirstRunMinutes = AverageTimeOfDay(period.Days.Where(d => d.FirstRunUtc is not null).Select(d => d.FirstRunUtc!.Value), tz);
        period.AvgLastRunMinutes = AverageTimeOfDay(period.Days.Where(d => d.LastRunUtc is not null).Select(d => d.LastRunUtc!.Value), tz);
        return (period, stops);
    }

    private static void Fill(PeriodFigures f, List<ReportSegment> merged, List<StopPeriod> stops, List<MachineDayInput> days)
    {
        var running = Hours(merged, ReportSegment.Running);
        var stopped = Hours(merged, ReportSegment.Stopped);
        var idle = Hours(merged, ReportSegment.Idle);
        var offline = Hours(merged, ReportSegment.Offline);

        f.RunningHours = Math.Round(running, 2);
        f.StoppedHours = Math.Round(stopped, 2);
        f.IdleHours = Math.Round(idle, 2);
        f.OfflineHours = Math.Round(offline, 2);
        f.Stops = stops.Count;
        f.Starts = merged.Count(s => s.Kind == ReportSegment.Running);
        f.ShortStops = stops.Count(s => s.Minutes < ShortStopMinutes);
        f.ShortStopHours = Math.Round(stops.Where(s => s.Minutes < ShortStopMinutes).Sum(s => s.Minutes) / 60, 2);
        f.UptimePercent = Uptime(running, stopped);
        f.MtbfMinutes = stops.Count > 0 ? Math.Round(running * 60 / stops.Count, 1) : null;
        f.MttrMinutes = stops.Count > 0 ? Math.Round(stopped * 60 / stops.Count, 1) : null;
        f.Dropouts = days.Sum(d => d.Report.OfflineEvents);

        // Only days with connectivity records can say how much of the time was watched.
        var recorded = days.Where(d => d.Report.HasConnectivityData).SelectMany(d => d.Report.Segments).ToList();
        var watched = recorded.Where(s => s.Kind is ReportSegment.Running or ReportSegment.Stopped or ReportSegment.Idle).Sum(s => s.Minutes);
        var unwatched = recorded.Where(s => s.Kind == ReportSegment.Offline).Sum(s => s.Minutes);
        f.MonitoredPercent = watched + unwatched > 0 ? Math.Round(watched / (watched + unwatched) * 100, 1) : null;
    }

    /// <summary>A board or the whole selection, added up from its machines.</summary>
    private static T Fill<T>(T f, List<MachinePeriod> members, List<StopPeriod> stops) where T : PeriodFigures
    {
        var running = members.Sum(m => m.RunningHours);
        var stopped = members.Sum(m => m.StoppedHours);
        f.RunningHours = Math.Round(running, 2);
        f.StoppedHours = Math.Round(stopped, 2);
        f.IdleHours = Math.Round(members.Sum(m => m.IdleHours), 2);
        f.OfflineHours = Math.Round(members.Sum(m => m.OfflineHours), 2);
        f.Stops = stops.Count;
        f.Starts = members.Sum(m => m.Starts);
        f.ShortStops = members.Sum(m => m.ShortStops);
        f.ShortStopHours = Math.Round(members.Sum(m => m.ShortStopHours), 2);
        f.UptimePercent = Uptime(running, stopped);
        f.MtbfMinutes = stops.Count > 0 ? Math.Round(running * 60 / stops.Count, 1) : null;
        f.MttrMinutes = stops.Count > 0 ? Math.Round(stopped * 60 / stops.Count, 1) : null;
        f.Dropouts = members.Sum(m => m.Dropouts);

        var monitored = members.Where(m => m.MonitoredPercent is not null).ToList();
        var watched = monitored.Sum(m => m.RunningHours + m.StoppedHours + m.IdleHours);
        var total = watched + monitored.Sum(m => m.OfflineHours);
        f.MonitoredPercent = monitored.Count > 0 && total > 0 ? Math.Round(watched / total * 100, 1) : null;
        return f;
    }

    private static PeriodSummary Summarise(List<MachinePeriod> periods, List<StopPeriod> stops, IEnumerable<MachineDayInput> days, TimeZoneInfo tz)
    {
        var s = Fill(new PeriodSummary(), periods, stops);
        s.MachineCount = periods.Count;
        s.MachinesWorked = periods.Count(p => p.DaysWorked > 0);
        s.MachineDaysWorked = periods.Sum(p => p.DaysWorked);
        s.AvgFirstRunMinutes = AverageTimeOfDay(periods.SelectMany(p => p.Days).Where(d => d.FirstRunUtc is not null).Select(d => d.FirstRunUtc!.Value), tz);
        return s;
    }

    private static List<PeriodDay> Daily(DateOnly from, int dayCount, IReadOnlyDictionary<Guid, List<MachineDayInput>> days, List<MachinePeriod> periods, TimeZoneInfo tz)
    {
        var result = Enumerable.Range(0, dayCount).Select(i => new PeriodDay { Date = from.AddDays(i) }).ToDictionary(d => d.Date);
        var stopsOn = periods.SelectMany(p => p.Days.Select(d => (Key: (p.MachineId, d.Date), d.Stops))).ToDictionary(x => x.Key, x => x.Stops);
        foreach (var d in days.Values.SelectMany(l => l))
        {
            if (!result.TryGetValue(d.Date, out var day)) continue;
            var segs = d.Report.Segments;
            day.RunningHours += Hours(segs, ReportSegment.Running);
            day.StoppedHours += Hours(segs, ReportSegment.Stopped);
            if (d.Report.DidWork) day.MachinesWorked++;
            day.Stops += stopsOn.GetValueOrDefault((d.Report.MachineId, d.Date));

            AddByLocalHour(day.HourRunning, segs, ReportSegment.Running, d, tz);
            AddByLocalHour(day.HourStopped, segs, ReportSegment.Stopped, d, tz);
            AddByLocalHour(day.HourIdle, segs, ReportSegment.Idle, d, tz);
            AddByLocalHour(day.HourOffline, segs, ReportSegment.Offline, d, tz);
        }

        foreach (var day in result.Values)
        {
            day.UptimePercent = Uptime(day.RunningHours, day.StoppedHours);
            day.RunningHours = Math.Round(day.RunningHours, 2);
            day.StoppedHours = Math.Round(day.StoppedHours, 2);
            for (var h = 0; h < 24; h++)
            {
                day.HourRunning[h] = Math.Round(day.HourRunning[h], 1);
                day.HourStopped[h] = Math.Round(day.HourStopped[h], 1);
                day.HourIdle[h] = Math.Round(day.HourIdle[h], 1);
                day.HourOffline[h] = Math.Round(day.HourOffline[h], 1);
            }
        }
        return result.Values.OrderBy(d => d.Date).ToList();
    }

    // Hours of a DST day are 23 or 25; each elapsed hour is filed under the local clock hour it began at.
    private static void AddByLocalHour(double[] target, List<ReportSegment> segs, string kind, MachineDayInput d, TimeZoneInfo tz)
    {
        var length = (int)Math.Ceiling((d.EndUtc - d.StartUtc).TotalHours);
        var buckets = ReportSegment.MinutesByHour(segs, kind, d.StartUtc, length);
        for (var i = 0; i < buckets.Length; i++)
        {
            if (buckets[i] == 0) continue;
            target[TimeZoneInfo.ConvertTimeFromUtc(d.StartUtc.AddHours(i), tz).Hour] += buckets[i];
        }
    }

    private static double? AverageTimeOfDay(IEnumerable<DateTime> utc, TimeZoneInfo tz)
    {
        var minutes = utc.Select(t => TimeZoneInfo.ConvertTimeFromUtc(t, tz).TimeOfDay.TotalMinutes).ToList();
        return minutes.Count > 0 ? Math.Round(minutes.Average()) : null;
    }

    private static double Hours(IEnumerable<ReportSegment> segs, string kind) =>
        segs.Where(s => s.Kind == kind).Sum(s => (s.EndUtc - s.StartUtc).TotalHours);

    private static double Uptime(double running, double stopped) =>
        running + stopped > 0 ? Math.Round(running / (running + stopped) * 100, 1) : 0;
}
