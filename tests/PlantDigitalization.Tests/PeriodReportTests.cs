using PlantDigitalization.Modules.MachineMonitoring.Reports;

namespace PlantDigitalization.Tests;

public class PeriodReportTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly DateOnly D1 = new(2026, 10, 13);
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    private static DateTime T(DateOnly d, double hours) => d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(hours);

    private static ReportSegment S(DateOnly d, double from, double to, string kind) => new() { StartUtc = T(d, from), EndUtc = T(d, to), Kind = kind };

    /// <summary>A day of segments; the gaps are filled with idle so the day is whole, as the daily builder makes it.</summary>
    private static MachineDayInput Day(Guid machine, DateOnly d, params ReportSegment[] segments)
    {
        var all = new List<ReportSegment>();
        var cursor = T(d, 0);
        foreach (var s in segments.OrderBy(s => s.StartUtc))
        {
            if (s.StartUtc > cursor) all.Add(new ReportSegment { StartUtc = cursor, EndUtc = s.StartUtc, Kind = ReportSegment.Idle });
            all.Add(s);
            cursor = s.EndUtc;
        }
        if (cursor < T(d, 24)) all.Add(new ReportSegment { StartUtc = cursor, EndUtc = T(d, 24), Kind = ReportSegment.Idle });
        return new MachineDayInput(d, T(d, 0), T(d, 24), new MachineDailyReport
        {
            MachineId = machine, Ran = true, HasConnectivityData = true, Segments = all, CurrentStatus = "running",
        });
    }

    private static PeriodReport Build(DateOnly from, DateOnly to, Dictionary<Guid, List<MachineDayInput>> days,
        Dictionary<Guid, List<MachineDayInput>>? previous = null, IReadOnlyList<PeriodLayout>? layouts = null, TimeZoneInfo? tz = null)
    {
        var machines = days.Keys.Select((id, i) => new PeriodMachine(id, i + 1, $"M/C-0{i + 1}", Array.Empty<string>())).ToList();
        var n = to.DayNumber - from.DayNumber + 1;
        return PeriodReportBuilder.Build(from, to, from.AddDays(-n), from.AddDays(-1), tz ?? Utc, "UTC", false, T(to, 24),
            machines, layouts ?? [], days, previous ?? new());
    }

    [Fact]
    public void A_stop_over_midnight_is_one_stop_of_its_full_length_on_the_day_it_began()
    {
        var d2 = D1.AddDays(1);
        var r = Build(D1, d2, new()
        {
            [A] = [Day(A, D1, S(D1, 20, 23, "running"), S(D1, 23, 24, "stopped")), Day(A, d2, S(d2, 0, 1, "stopped"), S(d2, 1, 5, "running"))],
        });

        var m = Assert.Single(r.Machines);
        Assert.Equal(1, m.Stops);
        Assert.Equal(120, m.LongestStopMinutes);
        Assert.Equal(1, m.Days[0].Stops);
        Assert.Equal(0, m.Days[1].Stops);
        Assert.Equal(1, r.StopProfile.Single(b => b.Key == "gt120").Count);
        Assert.Equal(T(D1, 23), r.LongestStops.Single().StartUtc);
    }

    [Fact]
    public void Mean_time_between_stops_and_to_restart()
    {
        // 4 h running, a 30 min and a 3 min stop.
        var r = Build(D1, D1, new()
        {
            [A] = [Day(A, D1, S(D1, 8, 10, "running"), S(D1, 10, 10.5, "stopped"), S(D1, 10.5, 12, "running"), S(D1, 12, 12.05, "stopped"), S(D1, 12.05, 12.55, "running"))],
        });

        var m = r.Machines.Single();
        Assert.Equal(2, m.Stops);
        Assert.Equal(3, m.Starts);
        Assert.Equal(120, m.MtbfMinutes);
        Assert.Equal(16.5, m.MttrMinutes);
        Assert.Equal(1, m.ShortStops);
        Assert.Equal(87.9, m.UptimePercent);
        Assert.Equal(new[] { 1, 0, 0, 1, 0, 0 }, r.StopProfile.Select(b => b.Count));
    }

    [Fact]
    public void A_machine_that_never_stopped_has_no_mean_time_figures()
    {
        var r = Build(D1, D1, new() { [A] = [Day(A, D1, S(D1, 8, 16, "running"))] });
        Assert.Null(r.Machines.Single().MtbfMinutes);
        Assert.Null(r.Summary.MttrMinutes);
        Assert.Equal(100, r.Summary.UptimePercent);
    }

    [Fact]
    public void Days_boards_and_selection_add_up_from_the_same_stops()
    {
        var d2 = D1.AddDays(1);
        var days = new Dictionary<Guid, List<MachineDayInput>>
        {
            [A] = [Day(A, D1, S(D1, 8, 9, "stopped")), Day(A, d2, S(d2, 8, 9, "stopped"), S(d2, 10, 11, "stopped"))],
            [B] = [Day(B, D1, S(D1, 8, 12, "running")), Day(B, d2, S(d2, 8, 9, "stopped"))],
        };
        var layouts = new[] { new PeriodLayout(Guid.NewGuid(), "Hall 1", new HashSet<Guid> { A }), new PeriodLayout(Guid.NewGuid(), "Hall 2", new HashSet<Guid> { B }) };

        var r = Build(D1, d2, days, layouts: layouts);

        Assert.Equal(4, r.Summary.Stops);
        Assert.Equal(r.Summary.Stops, r.Days.Sum(d => d.Stops));
        Assert.Equal(r.Summary.Stops, r.Layouts.Sum(l => l.Stops));
        Assert.Equal(3, r.Layouts.Single(l => l.Name == "Hall 1").Stops);
        Assert.Equal(2, r.Summary.MachinesWorked);
        Assert.Equal(new[] { 1, 3 }, r.Days.Select(d => d.Stops));
    }

    [Fact]
    public void Hours_are_filed_under_the_plant_clock_hour()
    {
        var kolkata = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        var (start, end) = ReportService.Window(D1, kolkata);
        var day = new MachineDayInput(D1, start, end, new MachineDailyReport
        {
            MachineId = A, Ran = true, HasConnectivityData = true,
            Segments = [new ReportSegment { StartUtc = start, EndUtc = start.AddHours(1), Kind = ReportSegment.Stopped },
                        new ReportSegment { StartUtc = start.AddHours(1), EndUtc = end, Kind = ReportSegment.Idle }],
        });

        var r = PeriodReportBuilder.Build(D1, D1, D1.AddDays(-1), D1.AddDays(-1), kolkata, "Asia/Kolkata", false, end,
            [new PeriodMachine(A, 1, "M/C-01", [])], [], new Dictionary<Guid, List<MachineDayInput>> { [A] = [day] }, new Dictionary<Guid, List<MachineDayInput>>());

        // 18:30 UTC is midnight in Kolkata.
        Assert.Equal(60, r.Days.Single().HourStopped[0]);
        Assert.Equal(0, r.Days.Single().HourStopped[18]);
    }

    [Fact]
    public void Each_machine_is_compared_with_the_previous_period()
    {
        var prev = D1.AddDays(-1);
        var r = Build(D1, D1,
            new() { [A] = [Day(A, D1, S(D1, 8, 11, "running"), S(D1, 11, 12, "stopped"))] },
            previous: new() { [A] = [Day(A, prev, S(prev, 8, 12, "running"))] });

        var m = r.Machines.Single();
        Assert.Equal(75, m.UptimePercent);
        Assert.Equal(100, m.PreviousUptimePercent);
        Assert.Equal(0, m.PreviousStops);
        Assert.Equal(100, r.Previous.UptimePercent);
        Assert.Equal(prev, r.PreviousFrom);
    }
}
