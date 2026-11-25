using PlantDigitalization.Modules.MachineMonitoring.Reports;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Shifts;

namespace PlantDigitalization.Modules.Production.Oee;

/// <summary>
/// The time and part figures OEE is made of, in minutes. They add up across machines, shifts and days;
/// the ratios are always recomputed from the sums, never averaged.
/// <list type="bullet">
/// <item>Planned production time = elapsed shift time − planned break − planned stops (no plan, preventive maintenance).</item>
/// <item>Availability = run time ÷ planned production time.</item>
/// <item>Performance = (parts × standard cycle time) ÷ run time.</item>
/// <item>Quality = good parts ÷ all parts.</item>
/// </list>
/// </summary>
public sealed class OeeFigures
{
    public double ElapsedMinutes { get; set; }
    public double BreakMinutes { get; set; }
    public double PlannedStopMinutes { get; set; }
    public double PlannedMinutes { get; set; }
    public double RunMinutes { get; set; }
    public double StoppedMinutes { get; set; }
    public double IdleMinutes { get; set; }
    public double OfflineMinutes { get; set; }
    public int Good { get; set; }
    public int Reject { get; set; }
    /// <summary>Time the parts made should have taken at standard cycle time.</summary>
    public double IdealMinutes { get; set; }
    public double IdealGoodMinutes { get; set; }
    /// <summary>Parts that the planned production time allows at standard cycle time.</summary>
    public double TargetParts { get; set; }

    public int Total => Good + Reject;
    public double? Availability => PlannedMinutes > 0.5 ? Math.Min(1, RunMinutes / PlannedMinutes) : null;
    public double? Performance => RunMinutes > 0.5 ? Math.Min(1, IdealMinutes / RunMinutes) : null;
    public double? Quality => Total > 0 ? (double)Good / Total : null;
    public double? Oee => Availability is { } a && Performance is { } p ? a * p * (Quality ?? 1) : null;
    /// <summary>Unplanned time lost: planned production time the machine did not run.</summary>
    public double DowntimeMinutes => Math.Max(0, PlannedMinutes - RunMinutes);

    public void Add(OeeFigures o)
    {
        ElapsedMinutes += o.ElapsedMinutes; BreakMinutes += o.BreakMinutes; PlannedStopMinutes += o.PlannedStopMinutes;
        PlannedMinutes += o.PlannedMinutes; RunMinutes += o.RunMinutes; StoppedMinutes += o.StoppedMinutes;
        IdleMinutes += o.IdleMinutes; OfflineMinutes += o.OfflineMinutes; Good += o.Good; Reject += o.Reject;
        IdealMinutes += o.IdealMinutes; IdealGoodMinutes += o.IdealGoodMinutes; TargetParts += o.TargetParts;
    }

    public static OeeFigures Sum(IEnumerable<OeeFigures> items)
    {
        var total = new OeeFigures();
        foreach (var i in items) total.Add(i);
        return total;
    }
}

/// <summary>What the calculation needs to know about one machine besides its segments.</summary>
public sealed class MachineContext
{
    public required Guid MachineId { get; init; }
    public required double DefaultCycleSeconds { get; init; }
    public required IReadOnlyList<ProductionOrder> Orders { get; init; }
    /// <summary>Starts of stops whose reason is a planned one.</summary>
    public required IReadOnlySet<DateTime> PlannedStopStarts { get; init; }
    /// <summary>Cycle time of each component (material) on this machine, in seconds.</summary>
    public IReadOnlyDictionary<string, double> ComponentCycles { get; init; } = new Dictionary<string, double>();

    /// <summary>
    /// Cycle time for an order on this machine and where it comes from: the component's cycle time set for this
    /// machine, else the SAP routing's standard time, else the machine's default.
    /// </summary>
    public (double Seconds, string Source) CycleFor(ProductionOrder? o)
    {
        if (o is not null && ComponentCycles.TryGetValue(o.Material, out var c) && c > 0) return (c, CycleSources.Component);
        if (o is not null && o.StandardCycleSeconds > 0) return (o.StandardCycleSeconds, CycleSources.Routing);
        return (DefaultCycleSeconds, CycleSources.Machine);
    }

    /// <summary>Cycle time in force at a moment, for the order running then (see <see cref="CycleFor"/>).</summary>
    public double CycleAt(DateTime utc, DateTime nowUtc) => CycleFor(OrderAt(utc, nowUtc)).Seconds;

    public ProductionOrder? OrderAt(DateTime utc, DateTime nowUtc) =>
        Orders.FirstOrDefault(o => o.ActualStartUtc is { } s && s <= utc && utc < (o.ActualEndUtc ?? nowUtc.AddYears(1)));
}

public static class CycleSources
{
    public const string Component = "component";
    public const string Routing = "routing";
    public const string Machine = "machine";
}

public static class OeeMath
{
    /// <summary>OEE figures for one machine over one window (a shift, or an hour of one), up to <paramref name="clampUtc"/>.</summary>
    public static OeeFigures ForWindow(
        DateTime startUtc, DateTime endUtc, DateTime breakStartUtc, DateTime breakEndUtc, DateTime clampUtc, DateTime nowUtc,
        IReadOnlyList<ReportSegment> segments, IReadOnlyList<ProductionCount> counts, MachineContext m)
    {
        var f = new OeeFigures();
        var to = endUtc < clampUtc ? endUtc : clampUtc;
        if (to <= startUtc) return f;

        f.ElapsedMinutes = (to - startUtc).TotalMinutes;
        f.BreakMinutes = ShiftCalendar.Overlap(startUtc, to, breakStartUtc, breakEndUtc);

        foreach (var s in segments)
        {
            if (s.EndUtc <= startUtc || s.StartUtc >= to) continue;
            var minutes = ShiftCalendar.Overlap(s.StartUtc, s.EndUtc, startUtc, to)
                - ShiftCalendar.Overlap(s.StartUtc > startUtc ? s.StartUtc : startUtc, s.EndUtc < to ? s.EndUtc : to, breakStartUtc, breakEndUtc);
            if (minutes <= 0) continue;
            switch (s.Kind)
            {
                case ReportSegment.Running: f.RunMinutes += minutes; break;
                case ReportSegment.Stopped:
                    if (m.PlannedStopStarts.Contains(s.StartUtc)) f.PlannedStopMinutes += minutes; else f.StoppedMinutes += minutes;
                    break;
                case ReportSegment.Idle: f.IdleMinutes += minutes; break;
                default: f.OfflineMinutes += minutes; break;
            }
        }

        f.PlannedMinutes = Math.Max(0, f.ElapsedMinutes - f.BreakMinutes - f.PlannedStopMinutes);

        foreach (var c in counts)
        {
            if (c.TimestampUtc < startUtc || c.TimestampUtc >= to) continue;
            var cycle = m.CycleAt(c.TimestampUtc, nowUtc) / 60.0;
            f.Good += c.Good;
            f.Reject += c.Reject;
            f.IdealMinutes += (c.Good + c.Reject) * cycle;
            f.IdealGoodMinutes += c.Good * cycle;
        }

        var averageCycle = f.Total > 0 ? f.IdealMinutes / f.Total : m.CycleAt(startUtc.AddMinutes(f.ElapsedMinutes / 2), nowUtc) / 60.0;
        f.TargetParts = averageCycle > 0 ? f.PlannedMinutes / averageCycle : 0;
        return f;
    }

    public static OeeFigures ForShift(ShiftInstance s, DateTime clampUtc, DateTime nowUtc, IReadOnlyList<ReportSegment> segments, IReadOnlyList<ProductionCount> counts, MachineContext m) =>
        ForWindow(s.StartUtc, s.EndUtc, s.BreakStartUtc, s.BreakEndUtc, clampUtc, nowUtc, segments, counts, m);
}
