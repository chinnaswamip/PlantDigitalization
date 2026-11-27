using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Oee;
using PlantDigitalization.Modules.Production.Shifts;
using PlantDigitalization.Platform.Organisation;

namespace PlantDigitalization.Modules.Production.Jobs;

public sealed record RejectReasonDto(string Code, string Name, string Category, string? LocalName = null);

public sealed record OperatorOn(string Name, Guid? UserId, DateTime SignedOnUtc);

public sealed record JobOrder(string OrderNumber, string Material, string Description, int Made, int Rejected, double CycleSeconds, string CycleSource, bool Running);

public sealed record RejectionRow(long Id, Guid MachineId, string MachineName, string? OrderNumber, string? Material, DateOnly ShiftDate, string ShiftCode,
    DateTime AttributedUtc, int Quantity, string ReasonCode, string ReasonName, string Category, string Disposition, string? Remarks,
    string EnteredBy, DateTime EnteredUtc, bool Mine);

/// <summary>A component the machine can run, with its cycle time (Administration → Cycle Times).</summary>
public sealed record ComponentOption(string Material, string Description, double CycleSeconds);

public sealed record JobMachine(MachineInfo Machine, List<OperatorOn> Operators, List<JobOrder> Orders, List<JobOrder> PreviousOrders,
    OeeFigures Shift, List<RejectionRow> Rejections, List<ComponentOption> Components);

public sealed record StartJobInput(Guid MachineId, string Material, string? JobNumber, int? Quantity);

public sealed record JobsTodayResponse(ShiftDto? Shift, ShiftDto? Previous, DateTime NowUtc, List<JobMachine> Machines, List<RejectReasonDto> Reasons);

public sealed record RejectionInput(Guid MachineId, bool PreviousShift, string? OrderNumber, int Quantity, string ReasonCode, string? Disposition, string? Remarks);

public sealed record OperatorFigures(string Operator, int Shifts, List<string> Machines, OeeFigures Figures, int Untagged);

public sealed record OperatorWindowRow(string Operator, Guid MachineId, string MachineName, DateOnly ShiftDate, string ShiftCode, DateTime FromUtc, DateTime ToUtc,
    List<string> Orders, OeeFigures Figures, int Untagged, int Rejected);

public sealed record RejectTotal(string Key, string Label, string? Sub, int Quantity, int Entries);

public sealed record OperatorReportResponse(DateOnly From, DateOnly To, string? Shift, List<OperatorFigures> Operators, List<OperatorWindowRow> Windows,
    OeeFigures Total, List<RejectTotal> ByReason, List<RejectTotal> ByComponent, List<RejectTotal> ByMachine, List<RejectionRow> Rejections);

public sealed record ComponentRow(string Material, string Description, double CycleSeconds, DateTime UpdatedUtc, string UpdatedBy);

public sealed record MachineCycles(MachineInfo Machine, double DefaultCycleSeconds, List<ComponentRow> Components);

public sealed record MaterialOption(string Material, string Description);

public sealed record CycleTimesResponse(List<MachineCycles> Machines, List<MaterialOption> Materials);

/// <summary>
/// The operator's side of production: who runs which machine in a shift, the jobs run, the parts rejected
/// against each job, and the operator-wise report built from them. Also the component cycle times that set the target.
/// </summary>
public sealed class JobService(ProductionDbContext db, ProductionService production, TimeProvider clock)
{
    public const string NoOperator = "(no operator signed on)";
    public const int MaxQuantity = 9999;

    private static ShiftInstance? Previous(IReadOnlyList<ShiftDefinition> shifts, ShiftInstance s, TimeZoneInfo tz) =>
        ShiftCalendar.Between(shifts, s.Date.AddDays(-1), s.Date, tz).Where(x => x.EndUtc <= s.StartUtc).MaxBy(x => x.StartUtc);

    public async Task<List<RejectReasonDto>> ReasonsAsync(CancellationToken ct = default) =>
        (await db.RejectReasons.AsNoTracking().OrderBy(r => r.SortOrder).ToListAsync(ct)).Select(r => new RejectReasonDto(r.Code, r.Name, r.Category, r.LocalName)).ToList();

    private static RejectionRow Row(RejectionEntry e, IReadOnlyDictionary<Guid, string> names, IReadOnlyDictionary<string, RejectReason> reasons, Guid? me) =>
        new(e.Id, e.MachineId, names.GetValueOrDefault(e.MachineId, ""), e.OrderNumber, e.Material, e.ShiftDate, e.ShiftCode, e.AttributedUtc, e.Quantity,
            e.ReasonCode, reasons.TryGetValue(e.ReasonCode, out var r) ? r.Name : e.ReasonCode, r?.Category ?? "", e.Disposition, e.Remarks,
            e.EnteredByName, e.EnteredUtc, me is not null && e.EnteredBy == me);

    // ---------------------------------------------------------------- the operator's screen
    public async Task<JobsTodayResponse> TodayAsync(Plant plant, IReadOnlyList<Machine> machines, Guid? userId, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var tz = plant.ResolveTimeZone();
        var shifts = await production.ShiftsAsync(plant.Id, ct);
        var reasons = await db.RejectReasons.AsNoTracking().ToDictionaryAsync(r => r.Code, ct);
        var reasonList = reasons.Values.OrderBy(r => r.SortOrder).Select(r => new RejectReasonDto(r.Code, r.Name, r.Category, r.LocalName)).ToList();
        var shift = ShiftCalendar.At(shifts, now, tz);
        if (shift is null) return new(null, null, now, [], reasonList);
        var prev = Previous(shifts, shift, tz);
        var from = prev?.StartUtc ?? shift.StartUtc;

        var ids = machines.Select(m => m.Id).ToList();
        var names = machines.ToDictionary(m => m.Id, m => m.DisplayName);
        var profiles = await production.ProfilesAsync(ids, ct);
        var cycles = await production.ComponentCyclesAsync(ids, ct);
        var components = (await db.Components.AsNoTracking().Where(c => ids.Contains(c.MachineId)).OrderBy(c => c.Material).ToListAsync(ct)).ToLookup(c => c.MachineId);
        var counts = (await db.Counts.AsNoTracking().Where(c => ids.Contains(c.MachineId) && c.TimestampUtc >= from && c.RejectionId == null).ToListAsync(ct)).ToLookup(c => c.MachineId);
        var orders = (await db.Orders.AsNoTracking().Where(o => o.MachineId != null && ids.Contains(o.MachineId.Value) && o.ActualStartUtc != null && o.ActualStartUtc < now
            && (o.ActualEndUtc == null || o.ActualEndUtc > from)).ToListAsync(ct)).ToLookup(o => o.MachineId!.Value);
        var dates = new[] { shift.Date, prev?.Date ?? shift.Date }.Distinct().ToList();
        var rejections = (await db.Rejections.AsNoTracking().Where(r => ids.Contains(r.MachineId) && dates.Contains(r.ShiftDate)).ToListAsync(ct))
            .Where(r => (r.ShiftDate == shift.Date && r.ShiftCode == shift.Code) || (prev is not null && r.ShiftDate == prev.Date && r.ShiftCode == prev.Code)).ToList();
        var signOns = (await db.OperatorShifts.AsNoTracking().Where(o => ids.Contains(o.MachineId) && o.ShiftDate == shift.Date && o.ShiftCode == shift.Code)
            .OrderBy(o => o.SignedOnUtc).ToListAsync(ct)).ToLookup(o => o.MachineId);
        var figures = await production.WindowFiguresAsync(machines,
            machines.Select(m => new ProductionService.Window(m.Id, shift.StartUtc, shift.EndUtc, shift.BreakStartUtc, shift.BreakEndUtc)).ToList(), ct);

        List<JobOrder> OrdersIn(Machine m, ShiftInstance s)
        {
            var end = s.EndUtc < now ? s.EndUtc : now;
            var p = profiles.GetValueOrDefault(m.Id);
            return orders[m.Id].Where(o => o.ActualStartUtc < end && (o.ActualEndUtc ?? now) > s.StartUtc).OrderBy(o => o.ActualStartUtc).Select(o =>
            {
                var oFrom = o.ActualStartUtc!.Value > s.StartUtc ? o.ActualStartUtc.Value : s.StartUtc;
                var oTo = (o.ActualEndUtc ?? now) < end ? o.ActualEndUtc ?? now : end;
                var made = counts[m.Id].Where(c => c.TimestampUtc >= oFrom && c.TimestampUtc < oTo).Sum(c => c.Good + c.Reject);
                var rejected = rejections.Where(r => r.MachineId == m.Id && r.OrderNumber == o.OrderNumber && r.ShiftDate == s.Date && r.ShiftCode == s.Code).Sum(r => r.Quantity);
                var comp = cycles.TryGetValue(m.Id, out var mc) && mc.TryGetValue(o.Material, out var cs) && cs > 0 ? cs : (double?)null;
                var cycle = comp ?? (o.StandardCycleSeconds > 0 ? o.StandardCycleSeconds : p?.StandardCycleSeconds ?? 60);
                var source = comp is not null ? CycleSources.Component : o.StandardCycleSeconds > 0 ? CycleSources.Routing : CycleSources.Machine;
                return new JobOrder(o.OrderNumber, o.Material, o.MaterialDescription, made, rejected, cycle, source, o.ActualEndUtc is null && o.Status == OrderStatuses.Running);
            }).ToList();
        }

        var rows = machines.OrderBy(m => m.MachineNumber).Select((m, i) => new JobMachine(
            ProductionService.Info(m, profiles.GetValueOrDefault(m.Id)),
            signOns[m.Id].Select(o => new OperatorOn(o.OperatorName, o.UserId, o.SignedOnUtc)).ToList(),
            OrdersIn(m, shift), prev is null ? [] : OrdersIn(m, prev),
            figures[machines.ToList().IndexOf(m)].Figures,
            rejections.Where(r => r.MachineId == m.Id).OrderByDescending(r => r.EnteredUtc).Select(r => Row(r, names, reasons, userId)).ToList(),
            components[m.Id].Select(c => new ComponentOption(c.Material, c.Description, c.CycleSeconds)).ToList())).ToList();
        return new(ShiftDto.From(shift), prev is null ? null : ShiftDto.From(prev), now, rows, reasonList);
    }

    public async Task<OperatorShift> SignOnAsync(Plant plant, Machine machine, Guid? userId, string name, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var shifts = await production.ShiftsAsync(plant.Id, ct);
        var shift = ShiftCalendar.At(shifts, now, plant.ResolveTimeZone()) ?? throw new InvalidOperationException("No shift is running.");
        var last = await db.OperatorShifts.Where(o => o.MachineId == machine.Id && o.ShiftDate == shift.Date && o.ShiftCode == shift.Code)
            .OrderByDescending(o => o.SignedOnUtc).FirstOrDefaultAsync(ct);
        if (last is not null && (last.UserId == userId && userId is not null || last.OperatorName == name)) return last;
        var row = new OperatorShift { PlantId = plant.Id, MachineId = machine.Id, ShiftDate = shift.Date, ShiftCode = shift.Code, UserId = userId, OperatorName = name, SignedOnUtc = now };
        db.OperatorShifts.Add(row);
        await db.SaveChangesAsync(ct);
        return row;
    }

    public sealed record StartOutcome(ProductionOrder? Job, string? Error);

    /// <summary>
    /// The operator puts a component on the machine: the job running there ends and a new one starts with this component,
    /// so the target follows the component's cycle time. The job number is the operator's (a job card or lot number) or made up.
    /// </summary>
    public async Task<StartOutcome> StartJobAsync(Plant plant, Machine machine, StartJobInput input, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var component = await db.Components.AsNoTracking().FirstOrDefaultAsync(c => c.MachineId == machine.Id && c.Material == input.Material, ct);
        if (component is null) return new(null, "Set this component's cycle time for the machine first (Administration → Cycle Times).");
        if (input.Quantity is < 0 or > 1_000_000) return new(null, "Enter a quantity from 1 to 1,000,000, or leave it empty.");
        var number = input.JobNumber?.Trim() ?? "";
        if (number.Length > 20) return new(null, "A job number has at most 20 characters.");
        if (number.Length > 0 && await db.Orders.AnyAsync(o => o.OrderNumber == number, ct)) return new(null, $"Job {number} already exists; use another number or leave it empty.");
        if (number.Length == 0)
        {
            var prefix = $"J{TimeZoneInfo.ConvertTimeFromUtc(now, plant.ResolveTimeZone()):yyMMdd}-";
            var taken = await db.Orders.Where(o => o.OrderNumber.StartsWith(prefix)).Select(o => o.OrderNumber).ToListAsync(ct);
            var next = taken.Select(t => int.TryParse(t[prefix.Length..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
            number = $"{prefix}{next:000}";
        }

        var profile = await db.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.MachineId == machine.Id, ct);
        foreach (var running in await db.Orders.Where(o => o.MachineId == machine.Id && o.Status == OrderStatuses.Running).ToListAsync(ct))
        {
            running.Status = OrderStatuses.Completed;
            running.ActualEndUtc = now;
        }
        var job = new ProductionOrder
        {
            OrderNumber = number, PlantId = plant.Id, Material = component.Material, MaterialDescription = component.Description,
            WorkCenter = profile?.WorkCenter ?? machine.DisplayName, MachineId = machine.Id, PlannedQuantity = input.Quantity ?? 0,
            StandardCycleSeconds = component.CycleSeconds, PlannedStartUtc = now, PlannedEndUtc = now, Status = OrderStatuses.Running,
            ActualStartUtc = now, SyncedUtc = now,
        };
        db.Orders.Add(job);
        await db.SaveChangesAsync(ct);
        return new(job, null);
    }

    public sealed record RejectOutcome(RejectionEntry? Entry, string? Error);

    /// <summary>Records rejected parts against a job in the running or the previous shift, and moves them from good to rejected in the counts.</summary>
    public async Task<RejectOutcome> RejectAsync(Plant plant, Machine machine, RejectionInput input, Guid? userId, string userName, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var tz = plant.ResolveTimeZone();
        if (input.Quantity is < 1 or > MaxQuantity) return new(null, $"Enter a quantity from 1 to {MaxQuantity}.");
        if (!await db.RejectReasons.AnyAsync(r => r.Code == input.ReasonCode, ct)) return new(null, "Choose a reason.");
        var disposition = string.IsNullOrEmpty(input.Disposition) ? Dispositions.Scrap : input.Disposition;
        if (disposition is not (Dispositions.Scrap or Dispositions.Rework)) return new(null, "Disposition is scrap or rework.");

        var shifts = await production.ShiftsAsync(plant.Id, ct);
        var current = ShiftCalendar.At(shifts, now, tz);
        if (current is null) return new(null, "No shift is running.");
        var shift = input.PreviousShift ? Previous(shifts, current, tz) : current;
        if (shift is null) return new(null, "There is no previous shift.");
        var shiftEnd = shift.EndUtc < now ? shift.EndUtc : now;

        var from = shift.StartUtc;
        var to = shiftEnd;
        ProductionOrder? order = null;
        if (!string.IsNullOrEmpty(input.OrderNumber))
        {
            order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.OrderNumber == input.OrderNumber && o.MachineId == machine.Id, ct);
            if (order?.ActualStartUtc is null || order.ActualStartUtc >= shiftEnd || (order.ActualEndUtc ?? now) <= shift.StartUtc)
                return new(null, "That job did not run on this machine in this shift.");
            if (order.ActualStartUtc > from) from = order.ActualStartUtc.Value;
            if ((order.ActualEndUtc ?? now) < to) to = order.ActualEndUtc ?? now;
        }

        var made = await db.Counts.Where(c => c.MachineId == machine.Id && c.RejectionId == null && c.TimestampUtc >= from && c.TimestampUtc < to).SumAsync(c => c.Good + c.Reject, ct);
        var already = await db.Rejections.Where(r => r.MachineId == machine.Id && r.ShiftDate == shift.Date && r.ShiftCode == shift.Code
            && (order == null || r.OrderNumber == order.OrderNumber)).SumAsync(r => r.Quantity, ct);
        if (input.Quantity > made - already)
            return new(null, made - already <= 0 ? "No parts are left to reject on this job in this shift." : $"Only {made - already} parts made on this job in this shift are not yet rejected.");

        // Counted at the moment of entry, held inside the shift and the job it was entered for.
        var at = now < to ? now : to.AddSeconds(-1);
        if (at < from) at = from;
        var entry = new RejectionEntry
        {
            PlantId = plant.Id, MachineId = machine.Id, OrderNumber = order?.OrderNumber, Material = order?.Material, ShiftDate = shift.Date, ShiftCode = shift.Code,
            AttributedUtc = at, Quantity = input.Quantity, ReasonCode = input.ReasonCode, Disposition = disposition,
            Remarks = string.IsNullOrWhiteSpace(input.Remarks) ? null : input.Remarks.Trim()[..Math.Min(300, input.Remarks.Trim().Length)],
            EnteredBy = userId, EnteredByName = userName, EnteredUtc = now,
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Rejections.Add(entry);
        await db.SaveChangesAsync(ct);
        db.Counts.Add(new ProductionCount { MachineId = machine.Id, TimestampUtc = at, Good = -entry.Quantity, Reject = entry.Quantity, RejectionId = entry.Id });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(entry, null);
    }

    public async Task<RejectionEntry?> FindAsync(Guid plantId, long id, CancellationToken ct = default) =>
        await db.Rejections.FirstOrDefaultAsync(r => r.Id == id && r.PlantId == plantId, ct);

    /// <summary>Removes a rejection and its count row (the database cascades it).</summary>
    public async Task DeleteAsync(RejectionEntry e, CancellationToken ct = default)
    {
        await db.Counts.Where(c => c.RejectionId == e.Id).ExecuteDeleteAsync(ct);
        db.Rejections.Remove(e);
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- operator-wise report
    public async Task<OperatorReportResponse> ReportAsync(Plant plant, IReadOnlyList<Machine> machines, DateOnly from, DateOnly to, string? shiftCode, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var tz = plant.ResolveTimeZone();
        var shifts = await production.ShiftsAsync(plant.Id, ct);
        var ids = machines.Select(m => m.Id).ToList();
        var names = machines.ToDictionary(m => m.Id, m => m.DisplayName);
        var instances = ShiftCalendar.Between(shifts, from, to, tz).Where(s => (shiftCode == null || s.Code == shiftCode) && s.StartUtc < now).ToList();

        var signOns = (await db.OperatorShifts.AsNoTracking().Where(o => ids.Contains(o.MachineId) && o.ShiftDate >= from && o.ShiftDate <= to).ToListAsync(ct))
            .ToLookup(o => (o.MachineId, o.ShiftDate, o.ShiftCode));
        var windows = new List<(string Operator, ShiftInstance Shift, Guid MachineId, DateTime From, DateTime To)>();
        foreach (var s in instances)
            foreach (var m in machines.OrderBy(m => m.MachineNumber))
            {
                var list = signOns[(m.Id, s.Date, s.Code)].OrderBy(o => o.SignedOnUtc).ToList();
                if (list.Count == 0) { windows.Add((NoOperator, s, m.Id, s.StartUtc, s.EndUtc)); continue; }
                for (var i = 0; i < list.Count; i++)
                {
                    var start = i == 0 ? s.StartUtc : list[i].SignedOnUtc;
                    var end = i + 1 < list.Count ? list[i + 1].SignedOnUtc : s.EndUtc;
                    if (end > start) windows.Add((list[i].OperatorName, s, m.Id, start, end));
                }
            }

        var figures = await production.WindowFiguresAsync(machines,
            windows.Select(w => new ProductionService.Window(w.MachineId, w.From, w.To, w.Shift.BreakStartUtc, w.Shift.BreakEndUtc)).ToList(), ct);
        var reasons = await db.RejectReasons.AsNoTracking().ToDictionaryAsync(r => r.Code, ct);
        var rejections = (await db.Rejections.AsNoTracking().Where(r => ids.Contains(r.MachineId) && r.ShiftDate >= from && r.ShiftDate <= to
            && (shiftCode == null || r.ShiftCode == shiftCode)).ToListAsync(ct)).Where(r => r.AttributedUtc <= now).ToList();

        var rows = windows.Select((w, i) => new OperatorWindowRow(w.Operator, w.MachineId, names[w.MachineId], w.Shift.Date, w.Shift.Code, w.From, w.To < now ? w.To : now,
            figures[i].Orders, figures[i].Figures, figures[i].Untagged,
            rejections.Where(r => r.MachineId == w.MachineId && r.AttributedUtc >= w.From && r.AttributedUtc < w.To).Sum(r => r.Quantity))).ToList();

        var operators = rows.GroupBy(r => r.Operator).Select(g => new OperatorFigures(g.Key,
                g.Select(r => (r.ShiftDate, r.ShiftCode)).Distinct().Count(),
                g.Select(r => r.MachineName).Distinct().OrderBy(n => n).ToList(),
                OeeFigures.Sum(g.Select(r => r.Figures)), g.Sum(r => r.Untagged)))
            .OrderBy(o => o.Operator == NoOperator).ThenByDescending(o => o.Figures.Oee ?? -1).ToList();

        var materials = await db.Orders.AsNoTracking().Where(o => o.PlantId == plant.Id).Select(o => new { o.Material, o.MaterialDescription }).Distinct().ToListAsync(ct);
        var desc = materials.GroupBy(m => m.Material).ToDictionary(g => g.Key, g => g.First().MaterialDescription);
        List<RejectTotal> By(Func<RejectionEntry, string> key, Func<string, string> label, Func<string, string?> sub) =>
            rejections.GroupBy(key).Select(g => new RejectTotal(g.Key, label(g.Key), sub(g.Key), g.Sum(r => r.Quantity), g.Count())).OrderByDescending(x => x.Quantity).ToList();

        return new(from, to, shiftCode, operators, rows.OrderByDescending(r => r.FromUtc).ThenBy(r => r.MachineName).ToList(), OeeFigures.Sum(rows.Select(r => r.Figures)),
            By(r => r.ReasonCode, k => reasons.TryGetValue(k, out var x) ? x.Name : k, k => reasons.TryGetValue(k, out var x) ? x.Category : null),
            By(r => r.Material ?? "", k => k == "" ? "No job given" : k, k => desc.GetValueOrDefault(k)),
            By(r => names[r.MachineId], k => k, _ => null),
            rejections.OrderByDescending(r => r.EnteredUtc).Select(r => Row(r, names, reasons, null)).ToList());
    }

    // ---------------------------------------------------------------- component cycle times
    public async Task<CycleTimesResponse> CycleTimesAsync(Guid plantId, IReadOnlyList<Machine> machines, CancellationToken ct = default)
    {
        var ids = machines.Select(m => m.Id).ToList();
        var profiles = await production.ProfilesAsync(ids, ct);
        var rows = await db.Components.AsNoTracking().Where(c => ids.Contains(c.MachineId)).ToListAsync(ct);
        var materials = (await db.Orders.AsNoTracking().Where(o => o.PlantId == plantId).Select(o => new { o.Material, o.MaterialDescription }).Distinct().ToListAsync(ct))
            .Select(m => new MaterialOption(m.Material, m.MaterialDescription))
            .Concat(rows.Select(r => new MaterialOption(r.Material, r.Description)))
            .GroupBy(m => m.Material).Select(g => g.First()).OrderBy(m => m.Material).ToList();
        return new(machines.OrderBy(m => m.MachineNumber).Select(m => new MachineCycles(
            ProductionService.Info(m, profiles.GetValueOrDefault(m.Id)), profiles.GetValueOrDefault(m.Id)?.StandardCycleSeconds ?? 60,
            rows.Where(r => r.MachineId == m.Id).OrderBy(r => r.Material).Select(r => new ComponentRow(r.Material, r.Description, r.CycleSeconds, r.UpdatedUtc, r.UpdatedBy)).ToList())).ToList(),
            materials);
    }

    public async Task<MachineComponent> SetCycleAsync(Guid machineId, string material, string? description, double seconds, string user, CancellationToken ct = default)
    {
        var row = await db.Components.FirstOrDefaultAsync(c => c.MachineId == machineId && c.Material == material, ct);
        if (row is null)
        {
            var known = await db.Orders.AsNoTracking().Where(o => o.Material == material).Select(o => o.MaterialDescription).FirstOrDefaultAsync(ct);
            row = new MachineComponent { MachineId = machineId, Material = material, Description = description?.Trim() is { Length: > 0 } d ? d : known ?? "" };
            db.Components.Add(row);
        }
        else if (description?.Trim() is { Length: > 0 } d) row.Description = d;
        row.CycleSeconds = Math.Round(seconds, 1);
        row.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
        row.UpdatedBy = user;
        await db.SaveChangesAsync(ct);
        return row;
    }

    public async Task<bool> RemoveCycleAsync(Guid machineId, string material, CancellationToken ct = default) =>
        await db.Components.Where(c => c.MachineId == machineId && c.Material == material).ExecuteDeleteAsync(ct) > 0;

    public async Task<bool> SetDefaultCycleAsync(Guid machineId, double seconds, CancellationToken ct = default) =>
        await db.Profiles.Where(p => p.MachineId == machineId).ExecuteUpdateAsync(u => u.SetProperty(p => p.StandardCycleSeconds, Math.Round(seconds, 1)), ct) > 0;
}
