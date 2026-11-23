using PlantDigitalization.Modules.MachineMonitoring.Domain;

namespace PlantDigitalization.Modules.MachineMonitoring.Reports;

/// <summary>Everything the builder needs about one machine for one window, loaded by the caller.</summary>
public sealed record ReportInput(
    Guid MachineId,
    int MachineNumber,
    string DisplayName,
    DateTime WindowStartUtc,
    DateTime WindowEndUtc,
    /// <summary>End of the elapsed part of the window: now for today, the window end for past days.</summary>
    DateTime ClampUtc,
    /// <summary>Each lamp's last event before the window started, if any.</summary>
    IReadOnlyDictionary<string, bool> LampStateBefore,
    IReadOnlyList<MachineStatusEvent> WindowEvents,
    MachineConnectivityEvent? ConnectivityBefore,
    IReadOnlyList<MachineConnectivityEvent> WindowConnectivity,
    TimeSpan OfflineThreshold,
    /// <summary>For today: the live board status. For past days: null, and the day's last lamp state is used.</summary>
    string? LiveStatus);

/// <summary>
/// Turns lamp and connectivity history into a day of segments and hour figures.
/// A faithful port of the original ProductionReportService: red is stopped,
/// green or yellow is running (yellow is a warning on a machine still producing),
/// no lamp is idle, and time outside recorded online intervals is offline.
/// </summary>
public static class DailyReportBuilder
{
    public static MachineDailyReport Build(ReportInput i)
    {
        var report = new MachineDailyReport { MachineId = i.MachineId, MachineNumber = i.MachineNumber, DisplayName = i.DisplayName };

        var (online, offlineEvents) = OnlineIntervals(i.ConnectivityBefore, i.WindowConnectivity, i.WindowStartUtc, i.ClampUtc);
        report.HasConnectivityData = online is not null;
        report.OfflineEvents = offlineEvents;

        var red = i.LampStateBefore.GetValueOrDefault(SignalChannels.Stop);
        var yellow = i.LampStateBefore.GetValueOrDefault(SignalChannels.Warning);
        var green = i.LampStateBefore.GetValueOrDefault(SignalChannels.Run);

        var events = i.WindowEvents.Where(e => e.TimestampUtc >= i.WindowStartUtc && e.TimestampUtc < i.WindowEndUtc)
            .OrderBy(e => e.TimestampUtc).ToList();
        var monitoredSeconds = online?.Sum(x => (x.End - x.Start).TotalSeconds) ?? 0;

        if (events.Count == 0 && !red && !yellow && !green && monitoredSeconds <= 0)
        {
            report.Ran = false;
            report.CurrentStatus = MachineStatuses.Offline;
            report.OfflineHours = Math.Round((i.ClampUtc - i.WindowStartUtc).TotalHours, 1);
            report.Segments.Add(new ReportSegment
            {
                StartUtc = i.WindowStartUtc, EndUtc = i.ClampUtc,
                Kind = online is null ? ReportSegment.Unknown : ReportSegment.Offline,
            });
            return report;
        }

        report.Ran = true;

        var spans = new List<(DateTime Start, DateTime End, bool Red, bool Yellow, bool Green)>();
        var cursor = i.WindowStartUtc;
        foreach (var e in events)
        {
            if (e.TimestampUtc > i.ClampUtc) break;
            spans.Add((cursor, e.TimestampUtc, red, yellow, green));
            cursor = e.TimestampUtc;
            switch (e.LightColor)
            {
                case SignalChannels.Stop: red = e.IsOn; break;
                case SignalChannels.Warning: yellow = e.IsOn; break;
                case SignalChannels.Run: green = e.IsOn; break;
            }
        }
        spans.Add((cursor, i.ClampUtc, red, yellow, green));

        var segments = report.Segments;
        void Add(DateTime start, DateTime end, string kind)
        {
            if (end <= start) return;
            if (segments.Count > 0 && segments[^1].Kind == kind && segments[^1].EndUtc == start) segments[^1].EndUtc = end;
            else segments.Add(new ReportSegment { StartUtc = start, EndUtc = end, Kind = kind });
        }

        foreach (var span in spans)
        {
            if (span.End <= span.Start) continue;
            var kind = span.Red ? ReportSegment.Stopped
                : span.Green || span.Yellow ? ReportSegment.Running
                : ReportSegment.Idle;

            if (online is null)
            {
                Add(span.Start, span.End, span.End - span.Start > i.OfflineThreshold ? ReportSegment.Unknown : kind);
                continue;
            }

            var position = span.Start;
            foreach (var watched in Intersections(span.Start, span.End, online))
            {
                Add(position, watched.Start, ReportSegment.Offline);
                Add(watched.Start, watched.End, kind);
                position = watched.End;
            }
            Add(position, span.End, ReportSegment.Offline);
        }

        double HoursOf(string kind) => segments.Where(s => s.Kind == kind).Sum(s => (s.EndUtc - s.StartUtc).TotalHours);

        report.RunningHours = Math.Round(HoursOf(ReportSegment.Running), 1);
        report.StoppedHours = Math.Round(HoursOf(ReportSegment.Stopped), 1);
        report.IdleHours = Math.Round(HoursOf(ReportSegment.Idle), 1);
        report.OfflineHours = online is null ? 0 : Math.Round(HoursOf(ReportSegment.Offline), 1);
        report.StopEvents = events.Count(e => e.LightColor == SignalChannels.Stop && e.IsOn && e.TimestampUtc <= i.ClampUtc);

        var active = segments.Where(s => s.Kind is ReportSegment.Running or ReportSegment.Stopped).ToList();
        report.StartUtc = active.Count > 0 ? active[0].StartUtc : null;
        report.EndUtc = active.Count > 0 ? active[^1].EndUtc : null;

        // For a past day the status is how the day ended: offline if nothing was being heard at the end,
        // otherwise the last lamp state. A lamp carried in from days ago is not a status.
        var reportingAtEnd = online is null || online.Any(x => x.End >= i.ClampUtc);
        report.CurrentStatus = i.LiveStatus ?? (reportingAtEnd
            ? Engine.StateEngine.StatusOf(false, red, yellow, green)
            : MachineStatuses.Offline);
        return report;
    }

    /// <summary>
    /// The periods the machine was reporting, clipped to the window. Null when no
    /// connectivity covers the window at all (a day before heartbeats were recorded),
    /// which is different from an empty list (recorded, and offline throughout).
    /// </summary>
    public static (List<(DateTime Start, DateTime End)>? Intervals, int OfflineEvents) OnlineIntervals(
        MachineConnectivityEvent? before, IReadOnlyList<MachineConnectivityEvent> window, DateTime windowStart, DateTime windowEnd)
    {
        var events = window.Where(e => e.TimestampUtc >= windowStart && e.TimestampUtc < windowEnd).OrderBy(e => e.TimestampUtc).ToList();
        if (before is null && events.Count == 0) return (null, 0);

        var intervals = new List<(DateTime Start, DateTime End)>();
        var isOnline = before?.IsOnline ?? false;
        var segmentStart = windowStart;

        foreach (var e in events)
        {
            if (isOnline && !e.IsOnline)
            {
                // The machine stopped reporting at LastSeen, not when we noticed one threshold later.
                var stoppedAt = e.LastSeenUtc > segmentStart && e.LastSeenUtc <= e.TimestampUtc ? e.LastSeenUtc : e.TimestampUtc;
                intervals.Add((segmentStart, stoppedAt));
            }
            else if (!isOnline && e.IsOnline)
            {
                segmentStart = e.TimestampUtc;
            }
            isOnline = e.IsOnline;
        }
        if (isOnline) intervals.Add((segmentStart, windowEnd));

        var clipped = intervals
            .Select(x => (Start: x.Start < windowStart ? windowStart : x.Start, End: x.End > windowEnd ? windowEnd : x.End))
            .Where(x => x.End > x.Start)
            .ToList();

        return (clipped, events.Count(e => !e.IsOnline));
    }

    private static IEnumerable<(DateTime Start, DateTime End)> Intersections(DateTime start, DateTime end, List<(DateTime Start, DateTime End)> intervals)
    {
        foreach (var x in intervals)
        {
            var s = start > x.Start ? start : x.Start;
            var e = end < x.End ? end : x.End;
            if (e > s) yield return (s, e);
        }
    }
}
