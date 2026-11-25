using PlantDigitalization.Modules.MachineMonitoring.Reports;
using PlantDigitalization.Modules.Production.Counts;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Oee;
using PlantDigitalization.Modules.Production.Shifts;

namespace PlantDigitalization.Tests;

public class ProductionTests
{
    private static readonly DateTime Start = new(2026, 11, 23, 0, 30, 0, DateTimeKind.Utc);
    private static readonly Guid Id = Guid.NewGuid();

    private static ReportSegment S(int fromMin, int toMin, string kind) =>
        new() { StartUtc = Start.AddMinutes(fromMin), EndUtc = Start.AddMinutes(toMin), Kind = kind };

    private static MachineContext Ctx(double cycle = 60, params DateTime[] plannedStops) => new()
    {
        MachineId = Id, DefaultCycleSeconds = cycle, Orders = [], PlannedStopStarts = plannedStops.ToHashSet(),
    };

    private static List<ProductionCount> Parts(int count, int everyMinutes, int startMinute = 0, int rejects = 0) =>
        Enumerable.Range(0, count).Select(i => new ProductionCount
        {
            MachineId = Id, TimestampUtc = Start.AddMinutes(startMinute + i * everyMinutes), Good = i < rejects ? 0 : 1, Reject = i < rejects ? 1 : 0,
        }).ToList();

    [Fact]
    public void Oee_is_availability_times_performance_times_quality()
    {
        // 8 h shift with a 30 min break: 450 min planned. Ran 360, stopped 90. 300 parts at 60 s = 300 min ideal, 6 rejects.
        var segments = new[] { S(0, 240, ReportSegment.Running), S(240, 270, ReportSegment.Idle), S(270, 360, ReportSegment.Stopped), S(360, 480, ReportSegment.Running) };
        var f = OeeMath.ForWindow(Start, Start.AddHours(8), Start.AddMinutes(240), Start.AddMinutes(270), Start.AddHours(8), Start.AddHours(8),
            segments, Parts(300, 1, rejects: 6), Ctx());

        Assert.Equal(30, f.BreakMinutes, 3);
        Assert.Equal(450, f.PlannedMinutes, 3);
        Assert.Equal(360, f.RunMinutes, 3);
        Assert.Equal(0, f.IdleMinutes, 3);           // idle inside the break is not a loss
        Assert.Equal(0.8, f.Availability!.Value, 3);
        Assert.Equal(300.0 / 360, f.Performance!.Value, 3);
        Assert.Equal(294.0 / 300, f.Quality!.Value, 3);
        Assert.Equal(0.8 * (300.0 / 360) * (294.0 / 300), f.Oee!.Value, 3);
        Assert.Equal(450, f.TargetParts, 3);
    }

    [Fact]
    public void A_stop_with_a_planned_reason_leaves_planned_time()
    {
        var segments = new[] { S(0, 60, ReportSegment.Running), S(60, 120, ReportSegment.Stopped) };
        var f = OeeMath.ForWindow(Start, Start.AddMinutes(120), Start, Start, Start.AddMinutes(120), Start.AddMinutes(120),
            segments, [], Ctx(60, Start.AddMinutes(60)));

        Assert.Equal(60, f.PlannedStopMinutes, 3);
        Assert.Equal(60, f.PlannedMinutes, 3);
        Assert.Equal(1, f.Availability!.Value, 3);
    }

    [Fact]
    public void A_running_shift_counts_only_up_to_now()
    {
        var segments = new[] { S(0, 100, ReportSegment.Running) };
        var now = Start.AddMinutes(100);
        var f = OeeMath.ForWindow(Start, Start.AddHours(8), Start.AddHours(4), Start.AddHours(4).AddMinutes(30), now, now, segments, [], Ctx());
        Assert.Equal(100, f.ElapsedMinutes, 3);
        Assert.Equal(0, f.BreakMinutes, 3);
        Assert.Equal(1, f.Availability!.Value, 3);
    }

    [Fact]
    public void Sums_recompute_ratios_from_minutes()
    {
        var a = new OeeFigures { PlannedMinutes = 100, RunMinutes = 100 };
        var b = new OeeFigures { PlannedMinutes = 300, RunMinutes = 100 };
        Assert.Equal(0.5, OeeFigures.Sum([a, b]).Availability!.Value, 3); // not the average of 100% and 33%
    }

    [Theory]
    [InlineData("good=3,reject=1", 3, 1)]
    [InlineData("PART", 1, 0)]
    [InlineData("reject", 0, 1)]
    [InlineData("12", 12, 0)]
    [InlineData(" reject=2 ", 0, 2)]
    public void Count_payloads_are_read(string payload, int good, int reject)
    {
        Assert.Equal((good, reject), CountIngestionService.Parse(payload));
    }

    [Theory]
    [InlineData("")]
    [InlineData("LAMP_ON")]
    [InlineData("-4")]
    [InlineData("good=abc")]
    public void Unreadable_count_payloads_are_rejected(string payload)
    {
        Assert.Null(CountIngestionService.Parse(payload));
    }

    [Fact]
    public void The_night_shift_belongs_to_the_day_it_starts_and_runs_past_midnight()
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        var c = new ShiftDefinition { Code = "C", Name = "C", StartMinute = 22 * 60, DurationMinutes = 480, BreakOffsetMinutes = 240, BreakMinutes = 30 };
        var i = ShiftCalendar.Instance(c, new DateOnly(2026, 11, 23), tz);
        Assert.Equal(new DateTime(2026, 11, 23, 16, 30, 0, DateTimeKind.Utc), i.StartUtc);   // 22:00 IST
        Assert.Equal(new DateTime(2026, 11, 24, 0, 30, 0, DateTimeKind.Utc), i.EndUtc);     // 06:00 IST next day
        Assert.Equal(new DateTime(2026, 11, 23, 20, 30, 0, DateTimeKind.Utc), i.BreakStartUtc); // 02:00 IST

        var at = ShiftCalendar.At([c], new DateTime(2026, 11, 23, 22, 0, 0, DateTimeKind.Utc), tz); // 03:30 IST on the 24th
        Assert.Equal(new DateOnly(2026, 11, 23), at!.Date);
    }

    [Fact]
    public void The_component_cycle_time_on_the_machine_comes_before_the_routing_and_the_machine_default()
    {
        var order = new ProductionOrder { OrderNumber = "1", Material = "GN-3121", StandardCycleSeconds = 150, ActualStartUtc = Start };
        var ctx = new MachineContext
        {
            MachineId = Id, DefaultCycleSeconds = 60, Orders = [order], PlannedStopStarts = new HashSet<DateTime>(),
            ComponentCycles = new Dictionary<string, double> { ["GN-3121"] = 120 },
        };
        Assert.Equal((120d, CycleSources.Component), ctx.CycleFor(order));
        Assert.Equal(120, ctx.CycleAt(Start.AddMinutes(5), Start.AddHours(1)));

        var other = new ProductionOrder { OrderNumber = "2", Material = "GN-9999", StandardCycleSeconds = 150 };
        Assert.Equal((150d, CycleSources.Routing), ctx.CycleFor(other));
        Assert.Equal((60d, CycleSources.Machine), ctx.CycleFor(null));
    }

    [Fact]
    public void Target_follows_the_component_cycle_time()
    {
        var order = new ProductionOrder { OrderNumber = "1", Material = "GN-3121", StandardCycleSeconds = 150, ActualStartUtc = Start };
        MachineContext With(double cycle) => new()
        {
            MachineId = Id, DefaultCycleSeconds = 60, Orders = [order], PlannedStopStarts = new HashSet<DateTime>(),
            ComponentCycles = new Dictionary<string, double> { ["GN-3121"] = cycle },
        };
        var segs = new List<ReportSegment> { S(0, 60, ReportSegment.Running) };
        var none = new List<ProductionCount>();
        var at60 = OeeMath.ForWindow(Start, Start.AddMinutes(60), Start, Start, Start.AddMinutes(60), Start.AddMinutes(60), segs, none, With(60));
        var at120 = OeeMath.ForWindow(Start, Start.AddMinutes(60), Start, Start, Start.AddMinutes(60), Start.AddMinutes(60), segs, none, With(120));
        Assert.Equal(60, at60.TargetParts, 3);
        Assert.Equal(30, at120.TargetParts, 3);
    }

    [Fact]
    public void A_manual_rejection_row_moves_parts_from_good_to_rejected_without_changing_the_total()
    {
        var counts = Parts(10, 1);
        counts.Add(new ProductionCount { MachineId = Id, TimestampUtc = Start.AddMinutes(20), Good = -3, Reject = 3, RejectionId = 1 });
        var f = OeeMath.ForWindow(Start, Start.AddMinutes(60), Start, Start, Start.AddMinutes(60), Start.AddMinutes(60),
            [S(0, 60, ReportSegment.Running)], counts, Ctx(60));
        Assert.Equal(7, f.Good);
        Assert.Equal(3, f.Reject);
        Assert.Equal(10, f.Total);
        Assert.Equal(10, f.IdealMinutes, 3);
        Assert.Equal(0.7, f.Quality!.Value, 3);
    }
}
