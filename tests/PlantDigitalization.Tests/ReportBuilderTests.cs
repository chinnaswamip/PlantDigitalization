using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Reports;

namespace PlantDigitalization.Tests;

public class ReportBuilderTests
{
    private static readonly DateTime Day = new(2026, 10, 13, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Id = Guid.NewGuid();

    private static MachineStatusEvent E(int hour, int minute, string color, bool on) =>
        new() { MachineId = Id, LightColor = color, IsOn = on, TimestampUtc = Day.AddHours(hour).AddMinutes(minute) };

    private static MachineConnectivityEvent C(int hour, int minute, bool online, DateTime? lastSeen = null)
    {
        var t = Day.AddHours(hour).AddMinutes(minute);
        return new() { MachineId = Id, IsOnline = online, TimestampUtc = t, LastSeenUtc = lastSeen ?? t };
    }

    private static MachineDailyReport Build(
        IReadOnlyList<MachineStatusEvent> events, IReadOnlyList<MachineConnectivityEvent> connectivity,
        MachineConnectivityEvent? before = null, DateTime? clamp = null, Dictionary<string, bool>? lampsBefore = null) =>
        DailyReportBuilder.Build(new ReportInput(Id, 1, "M/C-01", Day, Day.AddDays(1), clamp ?? Day.AddDays(1),
            lampsBefore ?? new(), events, before, connectivity, TimeSpan.FromMinutes(3), null));

    [Fact]
    public void Splits_the_day_into_running_stopped_and_idle_hours()
    {
        var r = Build(
            new[] { E(8, 0, "green", true), E(10, 0, "red", true), E(10, 30, "red", false), E(16, 0, "green", false) },
            new[] { C(0, 0, true) });

        Assert.True(r.Ran);
        Assert.Equal(7.5, r.RunningHours);   // 08:00-10:00 and 10:30-16:00
        Assert.Equal(0.5, r.StoppedHours);
        Assert.Equal(16.0, r.IdleHours);     // 00:00-08:00 and 16:00-24:00
        Assert.Equal(0, r.OfflineHours);
        Assert.Equal(1, r.StopEvents);
        Assert.Equal(30, r.LongestStopMinutes);
        Assert.Equal(Day.AddHours(8), r.StartUtc);
        Assert.Equal(Day.AddHours(16), r.EndUtc);
        Assert.Equal(93.8, r.UptimePercent);
    }

    [Fact]
    public void Yellow_counts_as_running()
    {
        var r = Build(new[] { E(6, 0, "yellow", true), E(7, 0, "yellow", false) }, new[] { C(0, 0, true) });
        Assert.Equal(1.0, r.RunningHours);
    }

    [Fact]
    public void Time_outside_online_intervals_is_offline_from_when_it_was_last_heard()
    {
        // Lost at 12:00 (noticed at 12:03), back at 14:00.
        var r = Build(new[] { E(8, 0, "green", true) },
            new[] { C(0, 0, true), C(12, 3, false, lastSeen: Day.AddHours(12)), C(14, 0, true) });

        Assert.Equal(2.0, r.OfflineHours);
        Assert.Equal(1, r.OfflineEvents);
        Assert.Equal(14.0, r.RunningHours);
        Assert.True(r.HasConnectivityData);
    }

    [Fact]
    public void Days_before_connectivity_was_recorded_mark_long_silences_unknown()
    {
        var r = Build(new[] { E(8, 0, "green", true), E(8, 2, "green", false) }, Array.Empty<MachineConnectivityEvent>());

        Assert.False(r.HasConnectivityData);
        Assert.Equal(0, r.OfflineHours);
        Assert.Contains(r.Segments, s => s.Kind == ReportSegment.Unknown);
        Assert.Contains(r.Segments, s => s.Kind == ReportSegment.Running && s.Minutes == 2);
    }

    [Fact]
    public void A_machine_never_heard_did_not_run()
    {
        var r = Build(Array.Empty<MachineStatusEvent>(), Array.Empty<MachineConnectivityEvent>());
        Assert.False(r.Ran);
        Assert.Equal("offline", r.CurrentStatus);
    }

    [Fact]
    public void Clamp_cuts_the_day_and_ignores_later_events()
    {
        var r = Build(new[] { E(8, 0, "green", true), E(13, 0, "red", true) }, new[] { C(0, 0, true) }, clamp: Day.AddHours(12));

        Assert.Equal(4.0, r.RunningHours);
        Assert.Equal(0, r.StopEvents);
        Assert.Equal(12.0, r.RunningHours + r.IdleHours + r.StoppedHours + r.OfflineHours);
    }

    [Fact]
    public void Lamp_lit_before_midnight_carries_into_the_day()
    {
        var r = Build(Array.Empty<MachineStatusEvent>(), Array.Empty<MachineConnectivityEvent>(),
            before: C(-2, 0, true), lampsBefore: new() { ["green"] = true });
        Assert.Equal(24.0, r.RunningHours);
    }

    [Fact]
    public void Past_day_status_is_offline_when_nothing_was_heard_at_the_end()
    {
        // Red lamp lit days ago, controller gone since: not "stopped" for this day.
        var r = Build(Array.Empty<MachineStatusEvent>(), Array.Empty<MachineConnectivityEvent>(),
            before: C(-30, 0, false), lampsBefore: new() { ["red"] = true });
        Assert.Equal("offline", r.CurrentStatus);
        Assert.False(r.DidWork);
    }

    [Fact]
    public void Hour_buckets_split_segments_at_hour_boundaries()
    {
        var segments = new[] { new ReportSegment { StartUtc = Day.AddMinutes(30), EndUtc = Day.AddMinutes(90), Kind = ReportSegment.Stopped } };
        var buckets = ReportSegment.MinutesByHour(segments, ReportSegment.Stopped, Day);
        Assert.Equal(30, buckets[0], 3);
        Assert.Equal(30, buckets[1], 3);
    }

    [Fact]
    public void Plant_window_follows_daylight_saving()
    {
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var (start, end) = ReportService.Window(new DateOnly(2026, 3, 29), berlin);
        Assert.Equal(23, (end - start).TotalHours);

        var kolkata = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        var (ks, _) = ReportService.Window(new DateOnly(2026, 10, 14), kolkata);
        Assert.Equal(new DateTime(2026, 10, 13, 18, 30, 0, DateTimeKind.Utc), ks);
    }
}
