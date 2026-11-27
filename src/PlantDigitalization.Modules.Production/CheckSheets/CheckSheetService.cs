using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Shifts;
using PlantDigitalization.Platform.Organisation;

namespace PlantDigitalization.Modules.Production.CheckSheets;

/// <summary>One moment a check sheet falls due on a machine: the shift itself, or the n-th interval check in it.</summary>
public sealed record CheckSlot(string Key, int Index, DateOnly ShiftDate, string ShiftCode, DateTime OpensUtc, DateTime DueUtc);

public static class CheckSlots
{
    public static IEnumerable<CheckSlot> For(CheckSheetTemplate t, ShiftInstance s)
    {
        var d = s.Date.ToString("yyyyMMdd");
        if (t.Frequency != CheckFrequencies.Interval)
        {
            yield return new($"{d}-{s.Code}", 0, s.Date, s.Code, s.StartUtc, s.StartUtc.AddMinutes(t.GraceMinutes));
            yield break;
        }
        var step = Math.Max(15, t.IntervalMinutes);
        for (var k = 1; s.StartUtc.AddMinutes(k * step) < s.EndUtc; k++)
        {
            var opens = s.StartUtc.AddMinutes(k * step);
            yield return new($"{d}-{s.Code}-{k}", k, s.Date, s.Code, opens, opens.AddMinutes(t.GraceMinutes));
        }
    }

    public static bool Applies(CheckSheetTemplate t, string? process) =>
        t.Processes.Count == 0 || (process is not null && t.Processes.Contains(process, StringComparer.OrdinalIgnoreCase));
}

public static class SlotStatuses
{
    public const string Done = "done";        // filled in before it was due
    public const string Late = "late";        // filled in after it was due
    public const string Missed = "missed";    // past due, never filled in (history)
    public const string Overdue = "overdue";  // past due in the running shift, can still be filled in
    public const string Due = "due";          // open now
    public const string Upcoming = "upcoming";
}

public sealed record CheckItemDto(Guid Id, string Text, string Kind, string? Method, string? Unit, double? Nominal, double? Lower, double? Upper, string? LocalText = null);

public sealed record CheckTemplateDto(Guid Id, string Code, string Name, string? Description, string Frequency, int IntervalMinutes, int GraceMinutes,
    List<string> Processes, List<CheckItemDto> Items, string? LocalName = null);

public sealed record SlotRow(Guid TemplateId, string TemplateName, string SlotKey, int Index, DateTime OpensUtc, DateTime DueUtc, string Status,
    long? EntryId, DateTime? SubmittedUtc, string? SubmittedBy, int? FailedItems);

public sealed record MachineChecks(MachineInfo Machine, List<SlotRow> Slots);

public sealed record CheckCounts(int Due, int Overdue, int Done, int Failed, int Upcoming);

public sealed record CheckTodayResponse(ShiftDto? Shift, DateTime NowUtc, List<CheckTemplateDto> Templates, List<MachineChecks> Machines, CheckCounts Counts);

public sealed record CheckResultInput(Guid ItemId, bool? Ok, double? Value);

public sealed record CheckEntryInput(Guid TemplateId, Guid MachineId, string SlotKey, List<CheckResultInput> Results, string? Remarks);

public sealed record CheckResultDto(Guid ItemId, string Text, string Kind, string? Method, string? Unit, double? Nominal, double? Lower, double? Upper, bool Ok, double? Value);

public sealed record CheckEntryDto(long Id, Guid TemplateId, string TemplateName, Guid MachineId, string MachineName, string SlotKey, int Index,
    DateOnly ShiftDate, string ShiftCode, DateTime OpensUtc, DateTime DueUtc, DateTime SubmittedUtc, string SubmittedBy, bool Late, int FailedItems,
    string? OrderNumber, string? Remarks, List<CheckResultDto> Results);

public sealed record CheckStatRow(string Key, string Label, int Expected, int OnTime, int Late, int Missed, int Failed)
{
    public double? Compliance => Expected > 0 ? (double)OnTime / Expected : null;
    public double? Completion => Expected > 0 ? (double)(OnTime + Late) / Expected : null;
}

public sealed record FailedItemRow(Guid ItemId, string Text, string TemplateName, int NotOk, int Checked);

public sealed record MeasurementRow(Guid ItemId, string Text, string TemplateName, string? Unit, double? Nominal, double? Lower, double? Upper,
    int N, double? Mean, double? Min, double? Max, double? StdDev, double? Cpk, int OutOfLimits);

public sealed record CheckLogRow(long? EntryId, Guid MachineId, string MachineName, Guid TemplateId, string TemplateName, DateOnly ShiftDate, string ShiftCode, int Index,
    DateTime OpensUtc, DateTime DueUtc, DateTime? SubmittedUtc, string? SubmittedBy, string Status, int FailedItems, string? Remarks);

public sealed record CheckReportResponse(DateOnly From, DateOnly To, string? Shift, Guid? TemplateId, CheckStatRow Summary, int Open,
    List<CheckStatRow> Templates, List<CheckStatRow> Machines, List<CheckStatRow> Days, List<CheckStatRow> Shifts,
    List<FailedItemRow> FailedItems, List<MeasurementRow> Measurements, List<CheckLogRow> Log, List<CheckTemplateDto> AllTemplates);

public sealed record TrendPoint(DateTime SubmittedUtc, Guid MachineId, string MachineName, double Value, bool Ok, long EntryId);

public sealed record TrendResponse(CheckItemDto Item, string TemplateName, List<TrendPoint> Points);

/// <summary>
/// Check sheets: which checks fall due on which machines this shift, filling them in, and how well the
/// plant keeps to them (on time, late, missed, failed) with the measurements they record.
/// </summary>
public sealed class CheckSheetService(ProductionDbContext db, ProductionService production, TimeProvider clock)
{
    public async Task<List<CheckSheetTemplate>> TemplatesAsync(Guid plantId, CancellationToken ct = default) =>
        await db.CheckTemplates.AsNoTracking().Include(t => t.Items.OrderBy(i => i.SortOrder))
            .Where(t => t.PlantId == plantId && t.Active).OrderBy(t => t.SortOrder).ToListAsync(ct);

    public static CheckTemplateDto Dto(CheckSheetTemplate t) => new(t.Id, t.Code, t.Name, t.Description, t.Frequency, t.IntervalMinutes, t.GraceMinutes,
        t.Processes, t.Items.OrderBy(i => i.SortOrder).Select(i => new CheckItemDto(i.Id, i.Text, i.Kind, i.Method, i.Unit, i.Nominal, i.Lower, i.Upper, i.LocalText)).ToList(), t.LocalName);

    private static string Status(CheckSlot s, CheckEntry? e, DateTime now, bool runningShift) =>
        e is not null ? (e.SubmittedUtc <= s.DueUtc ? SlotStatuses.Done : SlotStatuses.Late)
        : s.OpensUtc > now ? SlotStatuses.Upcoming
        : s.DueUtc > now ? SlotStatuses.Due
        : runningShift ? SlotStatuses.Overdue : SlotStatuses.Missed;

    /// <summary>The running shift's checks for each machine, with what is done, due and overdue.</summary>
    public async Task<CheckTodayResponse> TodayAsync(Plant plant, IReadOnlyList<Machine> machines, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var tz = plant.ResolveTimeZone();
        var shifts = await production.ShiftsAsync(plant.Id, ct);
        var templates = await TemplatesAsync(plant.Id, ct);
        var shift = ShiftCalendar.At(shifts, now, tz);
        var profiles = await production.ProfilesAsync(machines.Select(m => m.Id), ct);
        var result = new List<MachineChecks>();
        if (shift is not null)
        {
            var ids = machines.Select(m => m.Id).ToList();
            var entries = (await db.CheckEntries.AsNoTracking()
                .Where(e => e.PlantId == plant.Id && e.ShiftDate == shift.Date && e.ShiftCode == shift.Code && ids.Contains(e.MachineId)).ToListAsync(ct))
                .ToDictionary(e => (e.TemplateId, e.MachineId, e.SlotKey));
            foreach (var m in machines.OrderBy(m => m.MachineNumber))
            {
                var p = profiles.GetValueOrDefault(m.Id);
                var slots = new List<SlotRow>();
                foreach (var t in templates.Where(t => CheckSlots.Applies(t, p?.Process)))
                    foreach (var s in CheckSlots.For(t, shift))
                    {
                        var e = entries.GetValueOrDefault((t.Id, m.Id, s.Key));
                        slots.Add(new(t.Id, t.Name, s.Key, s.Index, s.OpensUtc, s.DueUtc, Status(s, e, now, true), e?.Id, e?.SubmittedUtc, e?.SubmittedByName, e?.FailedItems));
                    }
                if (slots.Count > 0) result.Add(new(ProductionService.Info(m, p), slots.OrderBy(s => s.OpensUtc).ThenBy(s => s.TemplateName).ToList()));
            }
        }
        var all = result.SelectMany(r => r.Slots).ToList();
        var counts = new CheckCounts(
            all.Count(s => s.Status == SlotStatuses.Due), all.Count(s => s.Status == SlotStatuses.Overdue),
            all.Count(s => s.Status is SlotStatuses.Done or SlotStatuses.Late), all.Count(s => s.FailedItems > 0), all.Count(s => s.Status == SlotStatuses.Upcoming));
        return new(shift is null ? null : ShiftDto.From(shift), now, templates.Select(Dto).ToList(), result, counts);
    }

    public sealed record SubmitOutcome(CheckEntry? Entry, string? Error, bool Conflict = false);

    /// <summary>Records a filled-in sheet for a slot of the running or the previous shift. Each slot is filled once.</summary>
    public async Task<SubmitOutcome> SubmitAsync(Plant plant, Machine machine, CheckEntryInput input, Guid? userId, string userName, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var tz = plant.ResolveTimeZone();
        var template = await db.CheckTemplates.AsNoTracking().Include(t => t.Items)
            .FirstOrDefaultAsync(t => t.Id == input.TemplateId && t.PlantId == plant.Id && t.Active, ct);
        if (template is null) return new(null, "Unknown check sheet.");
        var profile = await db.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.MachineId == machine.Id, ct);
        if (!CheckSlots.Applies(template, profile?.Process)) return new(null, "This check sheet does not apply to the machine.");

        var shifts = await production.ShiftsAsync(plant.Id, ct);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, tz));
        var recent = ShiftCalendar.Between(shifts, today.AddDays(-1), today, tz).Where(s => s.StartUtc <= now && s.EndUtc > now.AddHours(-12)).ToList();
        var slot = recent.SelectMany(s => CheckSlots.For(template, s)).FirstOrDefault(s => s.Key == input.SlotKey);
        if (slot is null) return new(null, "This check can no longer be filled in.");
        if (slot.OpensUtc > now) return new(null, "This check is not open yet.");
        if (await db.CheckEntries.AnyAsync(e => e.TemplateId == template.Id && e.MachineId == machine.Id && e.SlotKey == slot.Key, ct))
            return new(null, "This check has already been filled in.", true);

        var given = input.Results.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.Last());
        var results = new List<CheckResult>();
        foreach (var item in template.Items.OrderBy(i => i.SortOrder))
        {
            if (!given.TryGetValue(item.Id, out var r)) return new(null, $"Answer every line: \"{item.Text}\" is missing.");
            if (item.Kind == CheckItemKinds.Number)
            {
                if (r.Value is not { } v || double.IsNaN(v) || double.IsInfinity(v)) return new(null, $"Enter a value for \"{item.Text}\".");
                results.Add(new CheckResult { ItemId = item.Id, Value = Math.Round(v, 4), Ok = item.InLimits(v) });
            }
            else
            {
                if (r.Ok is not { } ok) return new(null, $"Mark \"{item.Text}\" OK or not OK.");
                results.Add(new CheckResult { ItemId = item.Id, Ok = ok });
            }
        }

        var order = await db.Orders.AsNoTracking().Where(o => o.MachineId == machine.Id && o.Status == OrderStatuses.Running)
            .Select(o => o.OrderNumber).FirstOrDefaultAsync(ct);
        var entry = new CheckEntry
        {
            PlantId = plant.Id, TemplateId = template.Id, MachineId = machine.Id, SlotKey = slot.Key, ShiftDate = slot.ShiftDate, ShiftCode = slot.ShiftCode,
            OpensUtc = slot.OpensUtc, DueUtc = slot.DueUtc, SubmittedUtc = now, SubmittedBy = userId, SubmittedByName = userName,
            FailedItems = results.Count(r => !r.Ok), OrderNumber = order,
            Remarks = string.IsNullOrWhiteSpace(input.Remarks) ? null : input.Remarks.Trim()[..Math.Min(500, input.Remarks.Trim().Length)],
            Results = results,
        };
        db.CheckEntries.Add(entry);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return new(null, "This check has already been filled in.", true); }
        return new(entry, null);
    }

    public async Task<CheckEntryDto?> EntryAsync(Guid plantId, long id, IReadOnlyList<Machine> machines, CancellationToken ct = default)
    {
        var e = await db.CheckEntries.AsNoTracking().Include(x => x.Results).FirstOrDefaultAsync(x => x.Id == id && x.PlantId == plantId, ct);
        var machine = e is null ? null : machines.FirstOrDefault(m => m.Id == e.MachineId);
        if (e is null || machine is null) return null;
        var t = await db.CheckTemplates.AsNoTracking().Include(x => x.Items).FirstAsync(x => x.Id == e.TemplateId, ct);
        var items = t.Items.ToDictionary(i => i.Id);
        var index = CheckIndex(e.SlotKey);
        return new(e.Id, t.Id, t.Name, machine.Id, machine.DisplayName, e.SlotKey, index, e.ShiftDate, e.ShiftCode, e.OpensUtc, e.DueUtc, e.SubmittedUtc,
            e.SubmittedByName, e.SubmittedUtc > e.DueUtc, e.FailedItems, e.OrderNumber, e.Remarks,
            e.Results.Where(r => items.ContainsKey(r.ItemId)).OrderBy(r => items[r.ItemId].SortOrder).Select(r =>
            {
                var i = items[r.ItemId];
                return new CheckResultDto(i.Id, i.Text, i.Kind, i.Method, i.Unit, i.Nominal, i.Lower, i.Upper, r.Ok, r.Value);
            }).ToList());
    }

    private static int CheckIndex(string key)
    {
        var parts = key.Split('-');
        return parts.Length > 2 && int.TryParse(parts[2], out var k) ? k : 0;
    }

    /// <summary>How well the checks were kept over a period: on time, late, missed and failed, with failing items and measurements.</summary>
    public async Task<CheckReportResponse> ReportAsync(Plant plant, IReadOnlyList<Machine> machines, DateOnly from, DateOnly to, string? shiftCode, Guid? templateId, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var tz = plant.ResolveTimeZone();
        var shifts = await production.ShiftsAsync(plant.Id, ct);
        var allTemplates = await TemplatesAsync(plant.Id, ct);
        var templates = allTemplates.Where(t => templateId is null || t.Id == templateId).ToList();
        var profiles = await production.ProfilesAsync(machines.Select(m => m.Id), ct);
        var running = ShiftCalendar.At(shifts, now, tz);
        var ids = machines.Select(m => m.Id).ToList();
        var tIds = templates.Select(t => t.Id).ToList();

        var entries = await db.CheckEntries.AsNoTracking().Include(e => e.Results)
            .Where(e => e.PlantId == plant.Id && e.ShiftDate >= from && e.ShiftDate <= to && ids.Contains(e.MachineId) && tIds.Contains(e.TemplateId)
                && (shiftCode == null || e.ShiftCode == shiftCode))
            .ToListAsync(ct);
        var byKey = entries.ToDictionary(e => (e.TemplateId, e.MachineId, e.SlotKey));

        var log = new List<CheckLogRow>();
        var open = 0;
        foreach (var s in ShiftCalendar.Between(shifts, from, to, tz).Where(s => (shiftCode == null || s.Code == shiftCode) && s.StartUtc <= now))
        {
            var isRunning = running is not null && running.Date == s.Date && running.Code == s.Code;
            foreach (var m in machines)
            {
                var p = profiles.GetValueOrDefault(m.Id);
                foreach (var t in templates.Where(t => CheckSlots.Applies(t, p?.Process)))
                    foreach (var slot in CheckSlots.For(t, s))
                    {
                        var e = byKey.GetValueOrDefault((t.Id, m.Id, slot.Key));
                        var status = Status(slot, e, now, isRunning);
                        if (status == SlotStatuses.Upcoming) continue;
                        if (status is SlotStatuses.Due) { open++; continue; }
                        log.Add(new(e?.Id, m.Id, m.DisplayName, t.Id, t.Name, slot.ShiftDate, slot.ShiftCode, slot.Index, slot.OpensUtc, slot.DueUtc,
                            e?.SubmittedUtc, e?.SubmittedByName, status, e?.FailedItems ?? 0, e?.Remarks));
                        if (status == SlotStatuses.Overdue) open++;
                    }
            }
        }

        // Overdue checks in the running shift can still be filled in: listed in the log, left out of the figures.
        CheckStatRow Stat(string key, string label, IEnumerable<CheckLogRow> rows)
        {
            var list = rows.Where(r => r.Status != SlotStatuses.Overdue).ToList();
            return new(key, label, list.Count, list.Count(r => r.Status == SlotStatuses.Done), list.Count(r => r.Status == SlotStatuses.Late),
                list.Count(r => r.Status == SlotStatuses.Missed), list.Count(r => r.FailedItems > 0));
        }

        var order = machines.ToDictionary(m => m.Id, m => m.MachineNumber);
        var shiftNames = shifts.ToDictionary(s => s.Code, s => s.Name);
        var items = templates.SelectMany(t => t.Items.Select(i => (Item: i, Template: t))).ToDictionary(x => x.Item.Id);
        var results = entries.SelectMany(e => e.Results).Where(r => items.ContainsKey(r.ItemId)).ToList();

        var failedItems = results.GroupBy(r => r.ItemId)
            .Select(g => new FailedItemRow(g.Key, items[g.Key].Item.Text, items[g.Key].Template.Name, g.Count(r => !r.Ok), g.Count()))
            .Where(f => f.NotOk > 0).OrderByDescending(f => f.NotOk).ToList();

        var measurements = items.Values.Where(x => x.Item.Kind == CheckItemKinds.Number).OrderBy(x => x.Template.SortOrder).ThenBy(x => x.Item.SortOrder).Select(x =>
        {
            var v = results.Where(r => r.ItemId == x.Item.Id && r.Value.HasValue).Select(r => r.Value!.Value).ToList();
            double? mean = v.Count > 0 ? v.Average() : null;
            double? sd = v.Count > 1 ? Math.Sqrt(v.Sum(a => (a - mean!.Value) * (a - mean.Value)) / (v.Count - 1)) : null;
            double? cpk = null;
            if (sd is > 0 && mean is { } mu)
            {
                var sides = new List<double>();
                if (x.Item.Upper is { } u) sides.Add((u - mu) / (3 * sd.Value));
                if (x.Item.Lower is { } l) sides.Add((mu - l) / (3 * sd.Value));
                if (sides.Count > 0) cpk = Math.Round(sides.Min(), 2);
            }
            return new MeasurementRow(x.Item.Id, x.Item.Text, x.Template.Name, x.Item.Unit, x.Item.Nominal, x.Item.Lower, x.Item.Upper, v.Count,
                mean is null ? null : Math.Round(mean.Value, 2), v.Count > 0 ? v.Min() : null, v.Count > 0 ? v.Max() : null,
                sd is null ? null : Math.Round(sd.Value, 2), cpk, v.Count(a => !x.Item.InLimits(a)));
        }).ToList();

        return new(from, to, shiftCode, templateId, Stat("all", "All checks", log), open,
            templates.Select(t => Stat(t.Id.ToString(), t.Name, log.Where(r => r.TemplateId == t.Id))).ToList(),
            log.GroupBy(r => r.MachineId).OrderBy(g => order.GetValueOrDefault(g.Key)).Select(g => Stat(g.Key.ToString(), g.First().MachineName, g)).ToList(),
            log.GroupBy(r => r.ShiftDate).OrderBy(g => g.Key).Select(g => Stat(g.Key.ToString("yyyy-MM-dd"), g.Key.ToString("dd MMM"), g)).ToList(),
            log.GroupBy(r => r.ShiftCode).OrderBy(g => g.Key).Select(g => Stat(g.Key, shiftNames.GetValueOrDefault(g.Key, g.Key), g)).ToList(),
            failedItems, measurements,
            log.OrderByDescending(r => r.SubmittedUtc ?? r.DueUtc).ToList(),
            allTemplates.Select(Dto).ToList());
    }

    /// <summary>Every recorded value of one measurement over the period, for its run chart against the limits.</summary>
    public async Task<TrendResponse?> TrendAsync(Plant plant, IReadOnlyList<Machine> machines, Guid itemId, DateOnly fromDay, DateOnly toDay, CancellationToken ct = default)
    {
        var item = await db.CheckItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, ct);
        if (item is null) return null;
        var template = await db.CheckTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == item.TemplateId && t.PlantId == plant.Id, ct);
        if (template is null) return null;
        var names = machines.ToDictionary(m => m.Id, m => m.DisplayName);
        var ids = names.Keys.ToList();
        var points = await (from r in db.CheckResults.AsNoTracking()
                            join e in db.CheckEntries.AsNoTracking() on r.EntryId equals e.Id
                            where r.ItemId == itemId && r.Value != null && e.ShiftDate >= fromDay && e.ShiftDate <= toDay && ids.Contains(e.MachineId)
                            orderby e.SubmittedUtc
                            select new { e.SubmittedUtc, e.MachineId, Value = r.Value!.Value, r.Ok, EntryId = e.Id }).ToListAsync(ct);
        return new(new CheckItemDto(item.Id, item.Text, item.Kind, item.Method, item.Unit, item.Nominal, item.Lower, item.Upper), template.Name,
            points.Select(p => new TrendPoint(p.SubmittedUtc, p.MachineId, names[p.MachineId], p.Value, p.Ok, p.EntryId)).ToList());
    }
}
