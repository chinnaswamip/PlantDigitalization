using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.Production.CheckSheets;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Shifts;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Organisation;

namespace PlantDigitalization.Demo;

/// <summary>
/// The demo plant's two check sheets, a history of them being filled in, and simulated operators who
/// fill in the running shift's checks, leaving some on the operator1 machines for the presenter.
/// </summary>
public static class DemoCheckSheets
{
    public const string ShiftCheck = "SOS-CHECK";
    public const string GearInspection = "GEAR-INSP";

    private static readonly string[] GearProcesses = ["Gear hobbing", "Gear shaping", "Gear shaving", "Gear grinding"];

    public static List<CheckSheetTemplate> Templates(Guid plantId)
    {
        var sos = new CheckSheetTemplate
        {
            PlantId = plantId, Code = ShiftCheck, Name = "Start-of-shift machine check", SortOrder = 1,
            Description = "Filled in by the operator before the machine runs, within 30 minutes of the shift starting.",
            Frequency = CheckFrequencies.Shift, GraceMinutes = 30,
        };
        sos.Items.AddRange([
            new() { SortOrder = 1, Text = "Lubrication oil level within the marks", Kind = CheckItemKinds.OkNotOk, Method = "Visual" },
            new() { SortOrder = 2, Text = "Coolant concentration", Kind = CheckItemKinds.Number, Method = "Refractometer", Unit = "%", Nominal = 6, Lower = 5, Upper = 8 },
            new() { SortOrder = 3, Text = "Hydraulic pressure", Kind = CheckItemKinds.Number, Method = "Pressure gauge", Unit = "bar", Nominal = 40, Lower = 35, Upper = 45 },
            new() { SortOrder = 4, Text = "Guards and door interlocks working", Kind = CheckItemKinds.OkNotOk, Method = "Functional check" },
            new() { SortOrder = 5, Text = "Emergency stop tested", Kind = CheckItemKinds.OkNotOk, Method = "Functional check" },
            new() { SortOrder = 6, Text = "Hob / cutter / insert condition", Kind = CheckItemKinds.OkNotOk, Method = "Visual" },
            new() { SortOrder = 7, Text = "Work area clean, no oil or chips on the floor (5S)", Kind = CheckItemKinds.OkNotOk, Method = "Visual" },
        ]);
        var gear = new CheckSheetTemplate
        {
            PlantId = plantId, Code = GearInspection, Name = "Gear in-process inspection", SortOrder = 2,
            Description = "One gear from the running order measured every 2 hours on gear cutting and finishing machines. Deviations from the drawing.",
            Frequency = CheckFrequencies.Interval, IntervalMinutes = 120, GraceMinutes = 30, Processes = [.. GearProcesses],
        };
        gear.Items.AddRange([
            new() { SortOrder = 1, Text = "Span over teeth (Wk), deviation", Kind = CheckItemKinds.Number, Method = "Span micrometer", Unit = "µm", Nominal = -25, Lower = -45, Upper = -5 },
            new() { SortOrder = 2, Text = "Outside diameter, deviation", Kind = CheckItemKinds.Number, Method = "OD micrometer", Unit = "µm", Nominal = -25, Lower = -50, Upper = 0 },
            new() { SortOrder = 3, Text = "Radial runout (Fr)", Kind = CheckItemKinds.Number, Method = "Runout tester", Unit = "µm", Nominal = 10, Upper = 25 },
            new() { SortOrder = 4, Text = "Profile and lead within DIN class 8", Kind = CheckItemKinds.OkNotOk, Method = "Gear tester" },
            new() { SortOrder = 5, Text = "No burrs, dents or chatter marks on teeth", Kind = CheckItemKinds.OkNotOk, Method = "Visual" },
        ]);
        foreach (var t in new[] { sos, gear }) foreach (var i in t.Items) i.TemplateId = t.Id;
        return [sos, gear];
    }

    /// <summary>Answers for one sheet as the operator of this machine would give them.</summary>
    internal static List<CheckResult> Answers(CheckSheetTemplate t, DemoMachine m, Random rng)
    {
        double Normal(double mean, double sd) => mean + sd * Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
        var shaky = m.Weakness is "quality" ? 1.6 : m.Weakness is "breakdown" ? 1.3 : 1.0;
        var list = new List<CheckResult>();
        foreach (var i in t.Items.OrderBy(i => i.SortOrder))
        {
            if (i.Kind == CheckItemKinds.Number)
            {
                double v = i.Text switch
                {
                    var s when s.StartsWith("Coolant") => Math.Round(Normal(6.3, 0.42 * shaky), 1),
                    var s when s.StartsWith("Hydraulic") => Math.Round(Normal(m.Weakness == "breakdown" ? 37.5 : 40, 1.6 * shaky), 1),
                    var s when s.StartsWith("Span") => Math.Round(Normal(m.Weakness == "quality" ? -17 : -24, 4.5 * shaky)),
                    var s when s.StartsWith("Outside") => Math.Round(Normal(-24, 6 * shaky)),
                    var s when s.StartsWith("Radial") => Math.Round(Math.Abs(Normal(m.Weakness == "quality" ? 14 : 10, 3.8 * shaky))),
                    _ => i.Nominal ?? 0,
                };
                list.Add(new CheckResult { ItemId = i.Id, Value = v, Ok = i.InLimits(v) });
            }
            else
            {
                var fail = 0.008;
                if (m.Weakness == "breakdown" && i.Text.StartsWith("Lubrication")) fail = 0.06;
                if (m.Weakness == "quality" && i.Text.StartsWith("Profile")) fail = 0.07;
                if (m.Weakness == "operator" && i.Text.StartsWith("Work area")) fail = 0.08;
                if (i.Text.StartsWith("Hob")) fail = 0.025;
                list.Add(new CheckResult { ItemId = i.Id, Ok = rng.NextDouble() >= fail });
            }
        }
        return list;
    }

    internal static string? Remark(List<CheckResult> results, CheckSheetTemplate t, Random rng)
    {
        var failed = results.Where(r => !r.Ok).Select(r => t.Items.First(i => i.Id == r.ItemId).Text).ToList();
        if (failed.Count == 0) return rng.NextDouble() < 0.04 ? "All OK" : null;
        var first = failed[0];
        return first switch
        {
            var s when s.StartsWith("Lubrication") => "Oil topped up, maintenance informed",
            var s when s.StartsWith("Coolant") => "Coolant concentration corrected",
            var s when s.StartsWith("Hydraulic") => "Pressure low, maintenance called",
            var s when s.StartsWith("Hob") => "Cutter worn, changed before start",
            var s when s.StartsWith("Work area") => "Area cleaned",
            var s when s.StartsWith("Span") || s.StartsWith("Outside") => "Offset corrected, next 5 pcs checked",
            var s when s.StartsWith("Radial") => "Arbor cleaned and re-clamped, re-checked OK",
            var s when s.StartsWith("Profile") => "Sent to QC lab, parts on hold",
            var s when s.StartsWith("No burrs") => "Deburred, cause checked",
            _ => "Informed supervisor",
        };
    }

    /// <summary>Adds the check sheets and their history to a demo plant that has none yet (new or existing database).</summary>
    public static async Task EnsureAsync(IServiceProvider sp, CancellationToken ct = default)
    {
        var o = sp.GetRequiredService<IOptions<DemoOptions>>().Value;
        var platform = sp.GetRequiredService<PlatformDbContext>();
        var production = sp.GetRequiredService<ProductionDbContext>();
        var monitoring = sp.GetRequiredService<MonitoringDbContext>();
        var clock = sp.GetRequiredService<TimeProvider>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Demo");

        var plant = await platform.Plants.AsNoTracking().FirstOrDefaultAsync(p => p.Code == o.PlantCode, ct);
        if (plant is null || await production.CheckTemplates.AnyAsync(t => t.PlantId == plant.Id, ct)) return;

        var templates = Templates(plant.Id);
        production.CheckTemplates.AddRange(templates);
        await production.SaveChangesAsync(ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var tz = plant.ResolveTimeZone();
        var shifts = await production.Shifts.AsNoTracking().Where(s => s.PlantId == plant.Id).ToListAsync(ct);
        var running = ShiftCalendar.At(shifts, now, tz);
        var machines = await monitoring.Machines.AsNoTracking().Where(m => m.PlantId == plant.Id).ToListAsync(ct);
        var defs = DemoPlant.Machines.ToDictionary(d => d.Name);
        var rng = new Random(2611);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, tz));
        var batch = new List<CheckEntry>();
        production.ChangeTracker.AutoDetectChangesEnabled = false;
        var count = 0;

        foreach (var s in ShiftCalendar.Between(shifts, today.AddDays(-o.HistoryDays), today, tz).Where(s => s.EndUtc <= (running?.StartUtc ?? now)))
            foreach (var m in machines.OrderBy(m => m.MachineNumber))
            {
                if (!defs.TryGetValue(m.DisplayName, out var d)) continue;
                foreach (var t in templates.Where(t => CheckSlots.Applies(t, d.Process)))
                    foreach (var slot in CheckSlots.For(t, s))
                    {
                        var missed = 0.035 + (d.Weakness == "operator" ? 0.08 : 0) + (s.Code == "C" ? 0.03 : 0) + (t.Frequency == CheckFrequencies.Interval ? 0.02 : 0);
                        var late = 0.07 + (d.Weakness == "operator" ? 0.1 : 0) + (s.Code == "C" ? 0.04 : 0);
                        var roll = rng.NextDouble();
                        if (roll < missed) continue;
                        var submitted = roll < missed + late
                            ? slot.DueUtc.AddMinutes(4 + rng.Next(80))
                            : slot.OpensUtc.AddMinutes(3 + rng.Next(Math.Max(4, t.GraceMinutes - 5)));
                        batch.Add(Entry(plant.Id, t, m.Id, slot, submitted, DemoPlant.Operators[rng.Next(DemoPlant.Operators.Length)], d, rng));
                        if (batch.Count >= 500) { count += await FlushAsync(production, batch, ct); }
                    }
            }
        count += await FlushAsync(production, batch, ct);
        production.ChangeTracker.AutoDetectChangesEnabled = true;
        log.LogWarning("Demo check sheets added: {Templates} sheets, {Entries} filled-in sheets of history", templates.Count, count);
    }

    internal static CheckEntry Entry(Guid plantId, CheckSheetTemplate t, Guid machineId, CheckSlot slot, DateTime submitted, string by, DemoMachine d, Random rng)
    {
        var results = Answers(t, d, rng);
        return new CheckEntry
        {
            PlantId = plantId, TemplateId = t.Id, MachineId = machineId, SlotKey = slot.Key, ShiftDate = slot.ShiftDate, ShiftCode = slot.ShiftCode,
            OpensUtc = slot.OpensUtc, DueUtc = slot.DueUtc, SubmittedUtc = submitted, SubmittedByName = by,
            FailedItems = results.Count(r => !r.Ok), Remarks = Remark(results, t, rng), Results = results,
        };
    }

    private static async Task<int> FlushAsync(ProductionDbContext db, List<CheckEntry> batch, CancellationToken ct)
    {
        if (batch.Count == 0) return 0;
        db.CheckEntries.AddRange(batch);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        var n = batch.Count;
        batch.Clear();
        return n;
    }
}

/// <summary>
/// Simulated operators filling in the running shift's checks a few minutes after each one opens. On the
/// machines listed in Demo:ChecksLeftOpen they fill a check in only two and a half hours after it opened,
/// so the presenter always finds checks to fill in there.
/// </summary>
public sealed class CheckSheetSimulator(IServiceScopeFactory scopes, IOptions<DemoOptions> demo, TimeProvider clock, ILogger<CheckSheetSimulator> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!demo.Value.Simulator) return;
        try { await Task.Delay(TimeSpan.FromSeconds(20), clock, stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await TickAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Check sheet simulator tick failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(60), clock, stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var sp = scope.ServiceProvider;
        var platform = sp.GetRequiredService<PlatformDbContext>();
        var production = sp.GetRequiredService<ProductionDbContext>();
        var monitoring = sp.GetRequiredService<MonitoringDbContext>();
        var plant = await platform.Plants.AsNoTracking().FirstOrDefaultAsync(p => p.Code == demo.Value.PlantCode, ct);
        if (plant is null) return;
        var templates = await production.CheckTemplates.AsNoTracking().Include(t => t.Items).Where(t => t.PlantId == plant.Id && t.Active).ToListAsync(ct);
        if (templates.Count == 0) return;

        var now = clock.GetUtcNow().UtcDateTime;
        var tz = plant.ResolveTimeZone();
        var shifts = await production.Shifts.AsNoTracking().Where(s => s.PlantId == plant.Id).ToListAsync(ct);
        var running = ShiftCalendar.At(shifts, now, tz);
        if (running is null) return;
        // Only the running shift: earlier shifts are history, where a check not filled in stays missed.
        var recent = new List<ShiftInstance> { running };
        var machines = await monitoring.Machines.AsNoTracking().Where(m => m.PlantId == plant.Id).ToListAsync(ct);
        var defs = DemoPlant.Machines.ToDictionary(d => d.Name);
        var leftOpen = new HashSet<string>(demo.Value.ChecksLeftOpen ?? [], StringComparer.OrdinalIgnoreCase);
        var keys = recent.Select(s => (s.Date, s.Code)).ToList();
        var dates = keys.Select(k => k.Date).Distinct().ToList();
        var done = (await production.CheckEntries.AsNoTracking().Where(e => e.PlantId == plant.Id && dates.Contains(e.ShiftDate))
            .Select(e => new { e.TemplateId, e.MachineId, e.SlotKey }).ToListAsync(ct)).Select(e => (e.TemplateId, e.MachineId, e.SlotKey)).ToHashSet();

        var added = 0;
        foreach (var s in recent)
            foreach (var m in machines)
            {
                if (!defs.TryGetValue(m.DisplayName, out var d)) continue;
                foreach (var t in templates.Where(t => CheckSlots.Applies(t, d.Process)))
                    foreach (var slot in CheckSlots.For(t, s))
                    {
                        if (done.Contains((t.Id, m.Id, slot.Key))) continue;
                        var h = Stable($"{slot.Key}|{m.MachineNumber}|{t.Code}");
                        var delay = leftOpen.Contains(d.Name) ? 150 : 4 + (int)(h % 22);
                        var at = slot.OpensUtc.AddMinutes(delay).AddSeconds(h % 50);
                        if (at > now) continue;
                        var rng = new Random((int)h);
                        production.CheckEntries.Add(DemoCheckSheets.Entry(plant.Id, t, m.Id, slot, at, DemoPlant.Operators[(int)(h % (uint)DemoPlant.Operators.Length)], d, rng));
                        added++;
                    }
            }
        if (added > 0)
        {
            await production.SaveChangesAsync(ct);
            logger.LogInformation("Demo operators filled in {Count} check sheets", added);
        }
    }

    private static uint Stable(string s)
    {
        var h = 2166136261u;
        foreach (var c in s) h = (h ^ c) * 16777619u;
        return h;
    }
}
