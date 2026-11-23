namespace PlantDigitalization.Modules.MachineMonitoring.Reports;

/// <summary>A stretch of the day in one state. Drives the timeline strip, the hourly view and every hour figure.</summary>
public sealed class ReportSegment
{
    public const string Running = "running";
    public const string Stopped = "stopped";
    public const string Idle = "idle";
    /// <summary>The controller was not reporting: nothing can be claimed about the machine.</summary>
    public const string Offline = "offline";
    /// <summary>Before connectivity was recorded, a gap longer than the threshold cannot be vouched for.</summary>
    public const string Unknown = "unknown";

    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public string Kind { get; set; } = Offline;

    public double Minutes => (EndUtc - StartUtc).TotalMinutes;

    /// <summary>Minutes of one kind in each hour of the window. Index 0 is the first hour of the plant's day.</summary>
    public static double[] MinutesByHour(IEnumerable<ReportSegment> segments, string kind, DateTime windowStartUtc, int hours = 24)
    {
        var buckets = new double[hours];
        foreach (var s in segments.Where(s => s.Kind == kind))
        {
            var position = s.StartUtc < windowStartUtc ? windowStartUtc : s.StartUtc;
            while (position < s.EndUtc)
            {
                var index = (int)Math.Floor((position - windowStartUtc).TotalHours);
                if (index >= hours) break;
                var bucketEnd = windowStartUtc.AddHours(index + 1);
                var sliceEnd = s.EndUtc < bucketEnd ? s.EndUtc : bucketEnd;
                buckets[index] += (sliceEnd - position).TotalMinutes;
                position = sliceEnd;
            }
        }
        return buckets;
    }
}

public sealed class MachineDailyReport
{
    public Guid MachineId { get; set; }
    public int MachineNumber { get; set; }
    public string DisplayName { get; set; } = "";
    /// <summary>running, warning, stopped, idle or offline.</summary>
    public string CurrentStatus { get; set; } = "offline";
    public bool Ran { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public double RunningHours { get; set; }
    public double StoppedHours { get; set; }
    public double IdleHours { get; set; }
    public double OfflineHours { get; set; }
    public int StopEvents { get; set; }
    public int OfflineEvents { get; set; }
    /// <summary>False for days before connectivity was recorded; offline time is then unknown, not zero.</summary>
    public bool HasConnectivityData { get; set; }
    public List<ReportSegment> Segments { get; set; } = new();

    public ReportSegment? LongestStop => Segments.Where(s => s.Kind == ReportSegment.Stopped).MaxBy(s => s.Minutes);
    public bool DidWork => Segments.Any(s => s.Kind is ReportSegment.Running or ReportSegment.Stopped);
    public double LongestStopMinutes => Math.Round(LongestStop?.Minutes ?? 0);
    public double AvgStopMinutes => StopEvents > 0 ? Math.Round(StoppedHours * 60.0 / StopEvents) : 0;
    public double MonitoredHours => Math.Round(RunningHours + StoppedHours + IdleHours, 1);

    /// <summary>Of the time we watched it working, the share spent running.</summary>
    public double UptimePercent => RunningHours + StoppedHours > 0
        ? Math.Round(RunningHours / (RunningHours + StoppedHours) * 100, 1) : 0;

    /// <summary>Of the elapsed day, the share we were watching at all.</summary>
    public double AvailabilityPercent
    {
        get
        {
            var total = MonitoredHours + OfflineHours;
            return total > 0 ? Math.Round(MonitoredHours / total * 100, 1) : 0;
        }
    }
}

