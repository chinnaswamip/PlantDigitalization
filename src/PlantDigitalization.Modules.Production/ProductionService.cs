using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Live;
using PlantDigitalization.Modules.MachineMonitoring.Reports;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Oee;
using PlantDigitalization.Modules.Production.Shifts;
using PlantDigitalization.Platform.Organisation;

namespace PlantDigitalization.Modules.Production;

public sealed record ShiftDto(DateOnly Date, string Code, string Name, DateTime StartUtc, DateTime EndUtc, DateTime BreakStartUtc, DateTime BreakEndUtc)
{
    public static ShiftDto From(ShiftInstance s) => new(s.Date, s.Code, s.Name, s.StartUtc, s.EndUtc, s.BreakStartUtc, s.BreakEndUtc);
}

public sealed record MachineInfo(Guid MachineId, int MachineNumber, string DisplayName, string Kind, string Process, string? Model, string? SignalSource, string? WorkCenter);

/// <summary>A job on a machine. <see cref="StandardCycleSeconds"/> is the cycle time used for its target; <see cref="CycleSource"/> says where it came from.</summary>
public sealed record OrderBrief(string OrderNumber, string Material, string MaterialDescription, int PlannedQuantity, int Produced, double StandardCycleSeconds, DateTime? ActualStartUtc, string CycleSource);

public sealed record LiveMachine(MachineInfo Machine, string Status, DateTime? StatusSinceUtc, OrderBrief? Order, OeeFigures Figures, int UntaggedStops);

public sealed record HourPoint(DateTime StartUtc, DateTime EndUtc, int Actual, double Target, double RunMinutes, double PlannedMinutes);

public sealed record ReasonTotal(string Code, string Name, string Category, string Color, bool IsPlanned, double Minutes, int Count);

public sealed record LiveResponse(ShiftDto? Shift, DateTime NowUtc, OeeFigures Totals, List<HourPoint> Hours, List<LiveMachine> Machines, List<ReasonTotal> Reasons, int UntaggedStops);

public sealed record FiguresRow(string Key, string Label, OeeFigures Figures);

public sealed record MachineFigures(MachineInfo Machine, OeeFigures Figures);

public sealed record OeeResponse(DateOnly From, DateOnly To, string? Shift, OeeFigures Summary, OeeFigures Previous,
    List<MachineFigures> Machines, List<FiguresRow> Days, List<FiguresRow> Shifts, List<FiguresRow> Kinds, List<ReasonTotal> Reasons);

public sealed record StopRow(Guid MachineId, string DisplayName, string Kind, DateTime StartUtc, DateTime EndUtc, double Minutes, bool Ongoing,
    string? ShiftCode, string? ReasonCode, string? ReasonName, string? Category, bool IsPlanned, string? Comment, string? EnteredBy, string? OrderNumber);

public sealed record MachineLoss(Guid MachineId, string DisplayName, double Minutes, int Count, int Untagged);

public sealed record DowntimeResponse(DateOnly From, DateOnly To, string? Shift, List<StopRow> Stops, List<ReasonTotal> Reasons,
    List<ReasonTotal> Categories, List<MachineLoss> Machines, double StoppedMinutes, double IdleMinutes, double OfflineMinutes, int Untagged);

public sealed record MachineDetail(MachineInfo Machine, string Status, DateTime? StatusSinceUtc, ShiftDto? Shift, OeeFigures Figures,
    OrderBrief? Order, List<HourPoint> Hours, List<StopRow> Stops, List<OrderBrief> NextOrders);

public sealed record OrderRow(string OrderNumber, string Operation, string Material, string MaterialDescription, string WorkCenter, Guid? MachineId, string? MachineName,
    int PlannedQuantity, string Unit, double StandardCycleSeconds, DateTime PlannedStartUtc, DateTime PlannedEndUtc, string Status,
    DateTime? ActualStartUtc, DateTime? ActualEndUtc, int Produced, int Good, int Reject, int ConfirmedYield, int ConfirmedScrap, DateTime SyncedUtc,
    double? ExpectedMinutes, double? ActualRunMinutes, string CycleSource);

/// <summary>
/// Answers the production questions: what each machine is making now and how it stands against target,
/// OEE over any period, where the time went and why, and how each SAP order is progressing.
/// Everything is computed from the monitoring history plus counts, so the figures always reconcile.
/// </summary>
public sealed class ProductionService(ProductionDbContext db, TimelineLoader timelines, LiveStateCache live, TimeProvider clock)
{
    public const int MaxDays = 62;
    /// <summary>Stops shorter than this are still lost time but do not ask for a reason.</summary>
    public const double ReasonThresholdMinutes = 2;

    private sealed record Loaded(
        Dictionary<Guid, List<ReportSegment>> Segments,
        ILookup<Guid, ProductionCount> Counts,
        Dictionary<Guid, MachineContext> Contexts,
        Dictionary<(Guid, DateTime), DowntimeEntry> Entries,
        Dictionary<string, DowntimeReason> Reasons,
        Dictionary<Guid, MachineProfile> Profiles);

    public async Task<List<ShiftDefinition>> ShiftsAsync(Guid plantId, CancellationToken ct = default) =>
        await db.Shifts.AsNoTracking().Where(s => s.PlantId == plantId).OrderBy(s => s.SortOrder).ToListAsync(ct);

    public async Task<List<DowntimeReason>> ReasonsAsync(CancellationToken ct = default) =>
        await db.Reasons.AsNoTracking().OrderBy(r => r.SortOrder).ToListAsync(ct);

    public async Task<Dictionary<Guid, MachineProfile>> ProfilesAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var list = ids.ToList();
        return await db.Profiles.AsNoTracking().Where(p => list.Contains(p.MachineId)).ToDictionaryAsync(p => p.MachineId, ct);
    }

    public static MachineInfo Info(Machine m, MachineProfile? p) =>
        new(m.Id, m.MachineNumber, m.DisplayName, p?.Kind ?? MachineKinds.Conventional, p?.Process ?? "", p?.Model, p?.SignalSource, p?.WorkCenter);

    private async Task<Loaded> LoadAsync(IReadOnlyList<Machine> machines, DateTime startUtc, DateTime endUtc, DateTime nowUtc, CancellationToken ct)
    {
        var ids = machines.Select(m => m.Id).ToList();
        var clamp = endUtc < nowUtc ? endUtc : nowUtc;
        // Start well before the window so a stop already running when it opens keeps its true start (its reason is keyed on it).
        var segments = await timelines.LoadAsync(ids, startUtc.AddHours(-12), endUtc, clamp, ct);

        var counts = (await db.Counts.AsNoTracking()
            .Where(c => ids.Contains(c.MachineId) && c.TimestampUtc >= startUtc && c.TimestampUtc < endUtc)
            .ToListAsync(ct)).ToLookup(c => c.MachineId);

        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.MachineId != null && ids.Contains(o.MachineId.Value) && o.ActualStartUtc != null && o.ActualStartUtc < endUtc
                && (o.ActualEndUtc == null || o.ActualEndUtc > startUtc.AddHours(-12)))
            .ToListAsync(ct);

        var entries = await db.DowntimeEntries.AsNoTracking()
            .Where(e => ids.Contains(e.MachineId) && e.StopStartUtc >= startUtc.AddHours(-12) && e.StopStartUtc < endUtc)
            .ToListAsync(ct);
        var reasons = await db.Reasons.AsNoTracking().ToDictionaryAsync(r => r.Code, ct);
        var profiles = await ProfilesAsync(ids, ct);
        var components = await ComponentCyclesAsync(ids, ct);

        var entryMap = entries.ToDictionary(e => (e.MachineId, e.StopStartUtc));
        var contexts = machines.ToDictionary(m => m.Id, m => new MachineContext
        {
            MachineId = m.Id,
            DefaultCycleSeconds = profiles.TryGetValue(m.Id, out var p) && p.StandardCycleSeconds > 0 ? p.StandardCycleSeconds : 60,
            Orders = orders.Where(o => o.MachineId == m.Id).OrderBy(o => o.ActualStartUtc).ToList(),
            PlannedStopStarts = entries.Where(e => e.MachineId == m.Id && reasons.TryGetValue(e.ReasonCode, out var r) && r.IsPlanned)
                .Select(e => e.StopStartUtc).ToHashSet(),
            ComponentCycles = components.GetValueOrDefault(m.Id) ?? new Dictionary<string, double>(),
        });
        return new Loaded(segments, counts, contexts, entryMap, reasons, profiles);
    }

    private static int Produced(ProductionOrder o, ILookup<Guid, ProductionCount> counts, DateTime nowUtc) =>
        o.MachineId is { } mid ? counts[mid].Where(c => c.TimestampUtc >= o.ActualStartUtc && c.TimestampUtc < (o.ActualEndUtc ?? nowUtc.AddYears(1))).Sum(c => c.Good) : 0;

    private static OrderBrief Brief(ProductionOrder o, int produced, MachineContext ctx)
    {
        var (cycle, source) = ctx.CycleFor(o);
        return new(o.OrderNumber, o.Material, o.MaterialDescription, o.PlannedQuantity, produced, cycle, o.ActualStartUtc, source);
    }

    /// <summary>Cycle time of each component on each machine.</summary>
    public async Task<Dictionary<Guid, Dictionary<string, double>>> ComponentCyclesAsync(IEnumerable<Guid> machineIds, CancellationToken ct = default)
    {
        var ids = machineIds.ToList();
        return (await db.Components.AsNoTracking().Where(c => ids.Contains(c.MachineId)).ToListAsync(ct))
            .GroupBy(c => c.MachineId).ToDictionary(g => g.Key, g => g.ToDictionary(c => c.Material, c => c.CycleSeconds));
    }

    // ---------------------------------------------------------------- live: the shift now
    public async Task<LiveResponse> LiveAsync(Plant plant, IReadOnlyList<Machine> machines, CancellationToken ct = default)
    {
        var tz = plant.ResolveTimeZone();
        var now = clock.GetUtcNow().UtcDateTime;
        var shifts = await ShiftsAsync(plant.Id, ct);
        var shift = ShiftCalendar.At(shifts, now, tz);
        if (shift is null) return new LiveResponse(null, now, new OeeFigures(), [], [], [], 0);

        var data = await LoadAsync(machines, shift.StartUtc, shift.EndUtc, now, ct);
        var orderCounts = await OrderCountsAsync(data, now, ct);

        var rows = new List<LiveMachine>();
        foreach (var m in machines)
        {
            var ctx = data.Contexts[m.Id];
            var figures = OeeMath.ForShift(shift, now, now, data.Segments[m.Id], data.Counts[m.Id].ToList(), ctx);
            var order = ctx.OrderAt(now, now);
            var state = live.Get(m.Id);
            var untagged = StopsOf(m, data, shift.StartUtc, now, now).Count(s => s.ReasonCode is null && s.Minutes >= ReasonThresholdMinutes);
            rows.Add(new LiveMachine(Info(m, data.Profiles.GetValueOrDefault(m.Id)), state.Status, state.StatusSinceUtc,
                order is null ? null : Brief(order, orderCounts.GetValueOrDefault(order.OrderNumber), ctx), figures, untagged));
        }

        var hours = Hours(shift, now, machines, data);
        var stops = machines.SelectMany(m => StopsOf(m, data, shift.StartUtc, now, now)).ToList();
        return new LiveResponse(ShiftDto.From(shift), now, OeeFigures.Sum(rows.Select(r => r.Figures)), hours, rows,
            ReasonTotals(stops, data.Reasons), rows.Sum(r => r.UntaggedStops));
    }

    /// <summary>Good parts made on each running order since it started, including before this window.</summary>
    private async Task<Dictionary<string, int>> OrderCountsAsync(Loaded data, DateTime now, CancellationToken ct)
    {
        var result = new Dictionary<string, int>();
        foreach (var o in data.Contexts.Values.SelectMany(c => c.Orders).Where(o => o.ActualEndUtc is null && o.MachineId is not null))
        {
            var mid = o.MachineId!.Value;
            var start = o.ActualStartUtc!.Value;
            result[o.OrderNumber] = await db.Counts.AsNoTracking().Where(c => c.MachineId == mid && c.TimestampUtc >= start).SumAsync(c => c.Good, ct);
        }
        return result;
    }

    private static List<HourPoint> Hours(ShiftInstance shift, DateTime now, IEnumerable<Machine> machines, Loaded data)
    {
        var points = new List<HourPoint>();
        for (var start = shift.StartUtc; start < shift.EndUtc; start = start.AddHours(1))
        {
            var end = start.AddHours(1) < shift.EndUtc ? start.AddHours(1) : shift.EndUtc;
            var sum = new OeeFigures();
            if (start < now)
                foreach (var m in machines)
                    sum.Add(OeeMath.ForWindow(start, end, shift.BreakStartUtc, shift.BreakEndUtc, now, now, data.Segments[m.Id], data.Counts[m.Id].ToList(), data.Contexts[m.Id]));
            // The target for an hour still to come is what the plan asks of it, so the chart shows the whole shift.
            var target = sum.TargetParts;
            if (start >= now || end > now)
            {
                var plannedFull = (end - start).TotalMinutes - ShiftCalendar.Overlap(start, end, shift.BreakStartUtc, shift.BreakEndUtc);
                target = machines.Sum(m => plannedFull * 60 / Math.Max(1, data.Contexts[m.Id].CycleAt(now, now)));
            }
            points.Add(new HourPoint(start, end, sum.Good, Math.Round(target, 1), Math.Round(sum.RunMinutes, 1), Math.Round(sum.PlannedMinutes, 1)));
        }
        return points;
    }

    // ---------------------------------------------------------------- stops and reasons
    private static IEnumerable<StopRow> StopsOf(Machine m, Loaded data, DateTime fromUtc, DateTime toUtc, DateTime nowUtc, IReadOnlyList<ShiftInstance>? shifts = null)
    {
        var profile = data.Profiles.GetValueOrDefault(m.Id);
        foreach (var s in data.Segments[m.Id])
        {
            if (s.Kind != ReportSegment.Stopped || s.EndUtc <= fromUtc || s.StartUtc >= toUtc) continue;
            // A stop belongs to the window it started in; one already running when the window opened is shown too.
            data.Entries.TryGetValue((m.Id, s.StartUtc), out var entry);
            var reason = entry is not null ? data.Reasons.GetValueOrDefault(entry.ReasonCode) : null;
            var ongoing = s.EndUtc >= nowUtc.AddSeconds(-1);
            var shift = shifts?.LastOrDefault(i => i.StartUtc <= s.StartUtc && s.StartUtc < i.EndUtc);
            yield return new StopRow(m.Id, m.DisplayName, profile?.Kind ?? MachineKinds.Conventional, s.StartUtc, s.EndUtc,
                Math.Round((s.EndUtc - s.StartUtc).TotalMinutes, 1), ongoing, shift?.Code,
                reason?.Code, reason?.Name, reason?.Category, reason?.IsPlanned ?? false, entry?.Comment, entry?.EnteredByName,
                data.Contexts[m.Id].OrderAt(s.StartUtc, nowUtc)?.OrderNumber);
        }
    }

    private static List<ReasonTotal> ReasonTotals(IEnumerable<StopRow> stops, Dictionary<string, DowntimeReason> reasons)
    {
        // Stops too short to ask a reason for are minor stops, a performance loss in their own right.
        var list = stops.GroupBy(s => s.ReasonCode ?? (s.Minutes < ReasonThresholdMinutes ? "minor" : ""))
            .Select(g =>
            {
                var r = g.Key.Length > 0 ? reasons.GetValueOrDefault(g.Key) : null;
                var (code, name, category, color) = g.Key switch
                {
                    "minor" => ("minor", $"Minor stops (under {ReasonThresholdMinutes:0} min)", "Minor stops", "#CBD5E1"),
                    "" => ("unassigned", "Reason not entered", "Not entered", "#94A3B8"),
                    _ => (g.Key, r?.Name ?? g.Key, r?.Category ?? "", r?.Color ?? "#94A3B8"),
                };
                return new ReasonTotal(code, name, category, color, r?.IsPlanned ?? false, Math.Round(g.Sum(s => s.Minutes), 1), g.Count());
            })
            .OrderByDescending(r => r.Minutes).ToList();
        return list;
    }

    // ---------------------------------------------------------------- OEE over a period
    public async Task<OeeResponse> OeeAsync(Plant plant, IReadOnlyList<Machine> machines, DateOnly from, DateOnly to, string? shiftCode, CancellationToken ct = default)
    {
        var tz = plant.ResolveTimeZone();
        var now = clock.GetUtcNow().UtcDateTime;
        var defs = (await ShiftsAsync(plant.Id, ct)).Where(s => shiftCode is null || s.Code == shiftCode).ToList();
        var (current, data) = await PeriodAsync(machines, defs, from, to, tz, now, ct);

        var days = to.DayNumber - from.DayNumber + 1;
        var (previous, previousData) = await PeriodAsync(machines, defs, from.AddDays(-days), from.AddDays(-1), tz, now, ct);
        var previousSum = OeeFigures.Sum(machines.SelectMany(m => previous.Select(s => Figures(s, m, previousData, now))));

        var cells = machines.SelectMany(m => current.Select(s => (Machine: m, Shift: s, Figures: Figures(s, m, data, now)))).ToList();
        var profiles = data.Profiles;

        var stops = machines.SelectMany(m => StopsOf(m, data, current.FirstOrDefault()?.StartUtc ?? now, current.LastOrDefault()?.EndUtc ?? now, now, current))
            .Where(s => current.Any(i => i.Contains(s.StartUtc)))
            .ToList();

        return new OeeResponse(from, to, shiftCode, OeeFigures.Sum(cells.Select(c => c.Figures)), previousSum,
            machines.Select(m => new MachineFigures(Info(m, profiles.GetValueOrDefault(m.Id)), OeeFigures.Sum(cells.Where(c => c.Machine.Id == m.Id).Select(c => c.Figures)))).ToList(),
            cells.GroupBy(c => c.Shift.Date).OrderBy(g => g.Key).Select(g => new FiguresRow(g.Key.ToString("yyyy-MM-dd"), g.Key.ToString("dd MMM"), OeeFigures.Sum(g.Select(c => c.Figures)))).ToList(),
            cells.GroupBy(c => (c.Shift.Code, c.Shift.Name)).OrderBy(g => g.Key.Code).Select(g => new FiguresRow(g.Key.Code, g.Key.Name, OeeFigures.Sum(g.Select(c => c.Figures)))).ToList(),
            cells.GroupBy(c => profiles.GetValueOrDefault(c.Machine.Id)?.Kind ?? MachineKinds.Conventional).OrderBy(g => g.Key)
                .Select(g => new FiguresRow(g.Key, g.Key == MachineKinds.Cnc ? "CNC machines" : "Conventional machines", OeeFigures.Sum(g.Select(c => c.Figures)))).ToList(),
            ReasonTotals(stops, data.Reasons));
    }

    private async Task<(List<ShiftInstance> Shifts, Loaded Data)> PeriodAsync(IReadOnlyList<Machine> machines, List<ShiftDefinition> defs,
        DateOnly from, DateOnly to, TimeZoneInfo tz, DateTime now, CancellationToken ct)
    {
        var instances = ShiftCalendar.Between(defs, from, to, tz).Where(i => i.StartUtc < now).ToList();
        var start = instances.Count > 0 ? instances.Min(i => i.StartUtc) : now;
        var end = instances.Count > 0 ? instances.Max(i => i.EndUtc) : now;
        return (instances, await LoadAsync(machines, start, end, now, ct));
    }

    private static OeeFigures Figures(ShiftInstance s, Machine m, Loaded data, DateTime now) =>
        OeeMath.ForShift(s, now, now, data.Segments[m.Id], data.Counts[m.Id].ToList(), data.Contexts[m.Id]);

    // ---------------------------------------------------------------- downtime analysis
    public async Task<DowntimeResponse> DowntimeAsync(Plant plant, IReadOnlyList<Machine> machines, DateOnly from, DateOnly to, string? shiftCode, CancellationToken ct = default)
    {
        var tz = plant.ResolveTimeZone();
        var now = clock.GetUtcNow().UtcDateTime;
        var defs = (await ShiftsAsync(plant.Id, ct)).Where(s => shiftCode is null || s.Code == shiftCode).ToList();
        var (instances, data) = await PeriodAsync(machines, defs, from, to, tz, now, ct);
        if (instances.Count == 0) return new DowntimeResponse(from, to, shiftCode, [], [], [], [], 0, 0, 0, 0);

        var stops = machines.SelectMany(m => StopsOf(m, data, instances[0].StartUtc, instances.Max(i => i.EndUtc) < now ? instances.Max(i => i.EndUtc) : now, now, instances))
            .Where(s => instances.Any(i => i.Contains(s.StartUtc)))
            .OrderByDescending(s => s.StartUtc).ToList();

        var figures = OeeFigures.Sum(machines.SelectMany(m => instances.Select(s => Figures(s, m, data, now))));
        var reasons = ReasonTotals(stops, data.Reasons);
        var categories = reasons.GroupBy(r => r.Category)
            .Select(g => new ReasonTotal(g.Key, g.Key, g.Key, g.First().Color, g.All(r => r.IsPlanned), Math.Round(g.Sum(r => r.Minutes), 1), g.Sum(r => r.Count)))
            .OrderByDescending(r => r.Minutes).ToList();
        var byMachine = stops.GroupBy(s => (s.MachineId, s.DisplayName))
            .Select(g => new MachineLoss(g.Key.MachineId, g.Key.DisplayName, Math.Round(g.Sum(s => s.Minutes), 1), g.Count(), g.Count(s => s.ReasonCode is null && s.Minutes >= ReasonThresholdMinutes)))
            .OrderByDescending(x => x.Minutes).ToList();

        return new DowntimeResponse(from, to, shiftCode, stops.Take(1500).ToList(), reasons, categories, byMachine,
            Math.Round(figures.StoppedMinutes + figures.PlannedStopMinutes, 1), Math.Round(figures.IdleMinutes, 1), Math.Round(figures.OfflineMinutes, 1),
            stops.Count(s => s.ReasonCode is null && s.Minutes >= ReasonThresholdMinutes));
    }

    /// <summary>Records (or changes) why a stop happened. The stop is identified by its machine and start.</summary>
    public async Task<DowntimeEntry?> TagAsync(Guid machineId, DateTime stopStartUtc, string reasonCode, string? comment, Guid? userId, string userName, CancellationToken ct = default)
    {
        if (!await db.Reasons.AnyAsync(r => r.Code == reasonCode, ct)) return null;
        var start = DateTime.SpecifyKind(stopStartUtc, DateTimeKind.Utc);
        var entry = await db.DowntimeEntries.FirstOrDefaultAsync(e => e.MachineId == machineId && e.StopStartUtc == start, ct);
        if (entry is null)
        {
            entry = new DowntimeEntry { MachineId = machineId, StopStartUtc = start };
            db.DowntimeEntries.Add(entry);
        }
        entry.ReasonCode = reasonCode;
        entry.Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim()[..Math.Min(300, comment.Trim().Length)];
        entry.EnteredBy = userId;
        entry.EnteredByName = userName;
        entry.EnteredUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return entry;
    }

    // ---------------------------------------------------------------- one machine, for the floor's machine panel
    public async Task<MachineDetail> MachineAsync(Plant plant, Machine machine, CancellationToken ct = default)
    {
        var tz = plant.ResolveTimeZone();
        var now = clock.GetUtcNow().UtcDateTime;
        var shifts = await ShiftsAsync(plant.Id, ct);
        var shift = ShiftCalendar.At(shifts, now, tz);
        var from = shift?.StartUtc.AddHours(-8) ?? now.AddHours(-16);
        var data = await LoadAsync([machine], from, shift?.EndUtc ?? now, now, ct);
        var ctx = data.Contexts[machine.Id];
        var figures = shift is null ? new OeeFigures() : OeeMath.ForShift(shift, now, now, data.Segments[machine.Id], data.Counts[machine.Id].ToList(), ctx);
        var order = ctx.OrderAt(now, now);
        var produced = order is null ? 0 : (await OrderCountsAsync(data, now, ct)).GetValueOrDefault(order.OrderNumber);
        var state = live.Get(machine.Id);
        var instances = ShiftCalendar.Between(shifts, DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(from, tz)).AddDays(-1),
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, tz)), tz);
        var stops = StopsOf(machine, data, from, now, now, instances).OrderByDescending(s => s.StartUtc).Take(25).ToList();

        var profile = data.Profiles.GetValueOrDefault(machine.Id);
        var next = profile?.WorkCenter is { } wc
            ? await db.Orders.AsNoTracking().Where(o => o.WorkCenter == wc && o.Status == OrderStatuses.Released).OrderBy(o => o.PlannedStartUtc).Take(3).ToListAsync(ct)
            : [];

        return new MachineDetail(Info(machine, profile), state.Status, state.StatusSinceUtc, shift is null ? null : ShiftDto.From(shift), figures,
            order is null ? null : Brief(order, produced, ctx), shift is null ? [] : Hours(shift, now, [machine], data), stops,
            next.Select(o => Brief(o, 0, ctx)).ToList());
    }

    // ---------------------------------------------------------------- figures for arbitrary windows (the operator report)
    public sealed record Window(Guid MachineId, DateTime StartUtc, DateTime EndUtc, DateTime BreakStartUtc, DateTime BreakEndUtc);

    /// <summary>OEE figures and stops still without a reason for each window, loaded in one pass over the span they cover.</summary>
    public async Task<List<(OeeFigures Figures, int Untagged, List<string> Orders)>> WindowFiguresAsync(
        IReadOnlyList<Machine> machines, IReadOnlyList<Window> windows, CancellationToken ct = default)
    {
        if (windows.Count == 0) return [];
        var now = clock.GetUtcNow().UtcDateTime;
        var used = machines.Where(m => windows.Any(w => w.MachineId == m.Id)).ToList();
        var data = await LoadAsync(used, windows.Min(w => w.StartUtc), windows.Max(w => w.EndUtc), now, ct);
        var byId = used.ToDictionary(m => m.Id);
        var result = new List<(OeeFigures, int, List<string>)>();
        foreach (var w in windows)
        {
            if (!byId.TryGetValue(w.MachineId, out var m)) { result.Add((new OeeFigures(), 0, [])); continue; }
            var ctx = data.Contexts[m.Id];
            var f = OeeMath.ForWindow(w.StartUtc, w.EndUtc, w.BreakStartUtc, w.BreakEndUtc, now, now, data.Segments[m.Id], data.Counts[m.Id].ToList(), ctx);
            var end = w.EndUtc < now ? w.EndUtc : now;
            var untagged = StopsOf(m, data, w.StartUtc, end, now).Count(x => x.StartUtc >= w.StartUtc && x.ReasonCode is null && x.Minutes >= ReasonThresholdMinutes);
            var orders = ctx.Orders.Where(o => o.ActualStartUtc < end && (o.ActualEndUtc ?? now) > w.StartUtc).Select(o => o.OrderNumber).ToList();
            result.Add((f, untagged, orders));
        }
        return result;
    }

    // ---------------------------------------------------------------- orders, target against actual
    public async Task<List<OrderRow>> OrdersAsync(Guid plantId, IReadOnlyList<Machine> machines, string? status, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var ids = machines.Select(m => m.Id).ToHashSet();
        var names = machines.ToDictionary(m => m.Id, m => m.DisplayName);
        var query = db.Orders.AsNoTracking().Where(o => o.PlantId == plantId);
        if (!string.IsNullOrEmpty(status)) query = query.Where(o => o.Status == status);
        var orders = await query.OrderByDescending(o => o.PlannedStartUtc).Take(400).ToListAsync(ct);
        orders = orders.Where(o => o.MachineId is null || ids.Contains(o.MachineId.Value)).ToList();

        var cycles = await ComponentCyclesAsync(ids, ct);
        var started = orders.Where(o => o.ActualStartUtc is not null && o.MachineId is not null).ToList();
        var countRows = new Dictionary<string, (int Good, int Reject)>();
        if (started.Count > 0)
        {
            var mids = started.Select(o => o.MachineId!.Value).Distinct().ToList();
            var min = started.Min(o => o.ActualStartUtc!.Value);
            var counts = await db.Counts.AsNoTracking().Where(c => mids.Contains(c.MachineId) && c.TimestampUtc >= min).ToListAsync(ct);
            var byMachine = counts.ToLookup(c => c.MachineId);
            foreach (var o in started)
            {
                var end = o.ActualEndUtc ?? now.AddYears(1);
                var mine = byMachine[o.MachineId!.Value].Where(c => c.TimestampUtc >= o.ActualStartUtc && c.TimestampUtc < end).ToList();
                countRows[o.OrderNumber] = (mine.Sum(c => c.Good), mine.Sum(c => c.Reject));
            }
        }

        return orders.Select(o =>
        {
            var (good, reject) = countRows.GetValueOrDefault(o.OrderNumber);
            var runEnd = o.ActualEndUtc ?? (o.ActualStartUtc is not null ? now : (DateTime?)null);
            var component = o.MachineId is { } m0 && cycles.TryGetValue(m0, out var mc) && mc.TryGetValue(o.Material, out var cs) && cs > 0 ? cs : (double?)null;
            var cycle = component ?? o.StandardCycleSeconds;
            var source = component is not null ? CycleSources.Component : CycleSources.Routing;
            return new OrderRow(o.OrderNumber, o.Operation, o.Material, o.MaterialDescription, o.WorkCenter, o.MachineId,
                o.MachineId is { } mid ? names.GetValueOrDefault(mid) : null, o.PlannedQuantity, o.Unit, cycle,
                o.PlannedStartUtc, o.PlannedEndUtc, o.Status, o.ActualStartUtc, o.ActualEndUtc, good + reject, good, reject,
                o.ConfirmedYield, o.ConfirmedScrap, o.SyncedUtc,
                cycle > 0 ? Math.Round(o.PlannedQuantity * cycle / 60, 1) : null,
                runEnd is { } re && o.ActualStartUtc is { } rs ? Math.Round((re - rs).TotalMinutes, 1) : null, source);
        }).ToList();
    }
}
