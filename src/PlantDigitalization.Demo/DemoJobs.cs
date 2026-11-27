using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Sap;
using PlantDigitalization.Modules.Production.Shifts;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Organisation;

namespace PlantDigitalization.Demo;

/// <summary>
/// The demo plant's people and job data: operator crews on a weekly shift rotation, component cycle times per
/// machine, a gear shop's reject reasons, and rejections entered by hand against jobs, as GNA records them.
/// </summary>
public static class DemoJobs
{
    public static readonly RejectReason[] Reasons =
    [
        new() { Code = "DIM", Name = "Dimension out of tolerance", Category = "Machining", SortOrder = 1 },
        new() { Code = "PROFILE", Name = "Profile / lead error", Category = "Gear quality", SortOrder = 2 },
        new() { Code = "RUNOUT", Name = "Runout high", Category = "Gear quality", SortOrder = 3 },
        new() { Code = "BURR", Name = "Burr / dent on teeth", Category = "Finish", SortOrder = 4 },
        new() { Code = "SURF", Name = "Surface finish / chatter marks", Category = "Finish", SortOrder = 5 },
        new() { Code = "BURN", Name = "Grinding burn", Category = "Finish", SortOrder = 6 },
        new() { Code = "SETUP", Name = "Setup / first-off piece", Category = "Setup", SortOrder = 7 },
        new() { Code = "MAT", Name = "Material / blank defect", Category = "Material", SortOrder = 8 },
        new() { Code = "HANDLE", Name = "Damaged in handling", Category = "Handling", SortOrder = 9 },
    ];

    /// <summary>Machines one operator looks after together.</summary>
    private static readonly string[][] Groups =
    [
        ["HOB-01", "HOB-02", "HOB-03"], ["HOB-04", "SHP-01", "SHP-02"], ["SHV-01", "GRD-01", "GRD-02"],
        ["TRN-01", "TRN-02", "TRN-03"], ["VMC-01", "VMC-02"], ["BRC-01", "DRL-01"],
    ];

    /// <summary>Three crews of six; each crew changes shift every week.</summary>
    private static readonly string[][] Crews =
    [
        ["Gurpreet Singh", "Harjeet Kaur", "Sunil Yadav", "Ramesh Kumar", "Manoj Sharma", "Balwinder Singh"],
        ["Amarjeet Singh", "Pooja Rani", "Vikas Kumar", "Rajesh Verma", "Sandeep Kaur", "Deepak Sharma"],
        ["Kuldeep Singh", "Ravi Shankar", "Naresh Pal", "Arun Kumar", "Jaswinder Singh", "Mohit Saini"],
    ];

    public static string OperatorFor(string machine, DateOnly date, string shiftCode)
    {
        var group = Array.FindIndex(Groups, g => g.Contains(machine));
        var shift = shiftCode switch { "A" => 0, "B" => 1, _ => 2 };
        var crew = (shift + date.DayNumber / 7) % 3;
        return Crews[crew][group < 0 ? 0 : group];
    }

    internal static string ReasonFor(DemoMachine d, Random r)
    {
        string[] pool = d.Process switch
        {
            "Gear hobbing" or "Gear shaping" => ["PROFILE", "PROFILE", "DIM", "RUNOUT", "BURR", "SETUP", "HANDLE"],
            "Gear shaving" => ["PROFILE", "DIM", "BURR", "SETUP"],
            "Gear grinding" or "Cylindrical grinding" => ["DIM", "DIM", "BURN", "SURF", "RUNOUT", "SETUP"],
            "CNC turning" or "Vertical machining" => ["DIM", "DIM", "SURF", "SETUP", "MAT", "HANDLE"],
            _ => ["DIM", "BURR", "MAT", "SETUP"],
        };
        return pool[r.Next(pool.Length)];
    }

    internal static string? Remark(string reason, Random r) => r.NextDouble() < 0.5 ? null : reason switch
    {
        "DIM" => "Offset corrected",
        "PROFILE" => "Hob shifted, re-checked on gear tester",
        "RUNOUT" => "Arbor cleaned, re-clamped",
        "BURR" => "Deburring tool changed",
        "SURF" => "Insert changed",
        "BURN" => "Wheel dressed, coolant checked",
        "SETUP" => "First-off pieces during setup",
        "MAT" => "Blank lot sent back to stores",
        _ => "Handling bin replaced",
    };

    /// <summary>Cycle time of a component on a machine: the machine's standard, a little faster or slower by component.</summary>
    public static double ComponentCycle(DemoMachine d, string material)
    {
        var h = 0u;
        foreach (var c in material + d.Name) h = (h ^ c) * 16777619u;
        var factor = 0.94 + (h % 13) / 100.0;   // 0.94 to 1.06
        return Math.Round(d.CycleSeconds * factor);
    }

    /// <summary>Adds what is missing to the demo plant: reasons, cycle times, crews, and rejections entered by hand (new or existing database).</summary>
    public static async Task EnsureAsync(IServiceProvider sp, CancellationToken ct = default)
    {
        var o = sp.GetRequiredService<IOptions<DemoOptions>>().Value;
        var platform = sp.GetRequiredService<PlatformDbContext>();
        var production = sp.GetRequiredService<ProductionDbContext>();
        var monitoring = sp.GetRequiredService<MonitoringDbContext>();
        var clock = sp.GetRequiredService<TimeProvider>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Demo");
        var plant = await platform.Plants.AsNoTracking().FirstOrDefaultAsync(p => p.Code == o.PlantCode, ct);
        if (plant is null) return;
        var machines = await monitoring.Machines.AsNoTracking().Where(m => m.PlantId == plant.Id).ToListAsync(ct);
        var defs = DemoPlant.Machines.ToDictionary(d => d.Name);
        var now = clock.GetUtcNow().UtcDateTime;
        var tz = plant.ResolveTimeZone();

        if (!await production.RejectReasons.AnyAsync(ct))
        {
            production.RejectReasons.AddRange(Reasons.Select(r => new RejectReason { Code = r.Code, Name = r.Name, Category = r.Category, SortOrder = r.SortOrder }));
            await production.SaveChangesAsync(ct);
        }

        var ids = machines.Select(m => m.Id).ToList();
        if (!await production.Components.AnyAsync(c => ids.Contains(c.MachineId), ct))
        {
            foreach (var m in machines)
                if (defs.TryGetValue(m.DisplayName, out var d))
                    foreach (var mat in d.Materials)
                        production.Components.Add(new MachineComponent
                        {
                            MachineId = m.Id, Material = mat, Description = DemoPlant.Materials.GetValueOrDefault(mat, mat),
                            CycleSeconds = ComponentCycle(d, mat), UpdatedUtc = now, UpdatedBy = "Plant Administrator",
                        });
            await production.SaveChangesAsync(ct);
        }

        var shifts = await production.Shifts.AsNoTracking().Where(s => s.PlantId == plant.Id).ToListAsync(ct);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, tz));
        var history = ShiftCalendar.Between(shifts, today.AddDays(-o.HistoryDays - 1), today, tz).Where(s => s.StartUtc <= now).ToList();
        var rng = new Random(2627);

        if (!await production.OperatorShifts.AnyAsync(x => x.PlantId == plant.Id, ct))
        {
            var rows = new List<OperatorShift>();
            foreach (var s in history)
                foreach (var m in machines)
                {
                    if (s.EndUtc <= now && rng.NextDouble() < 0.02) continue;   // now and then nobody signs on
                    rows.Add(new OperatorShift
                    {
                        PlantId = plant.Id, MachineId = m.Id, ShiftDate = s.Date, ShiftCode = s.Code,
                        OperatorName = OperatorFor(m.DisplayName, s.Date, s.Code), SignedOnUtc = s.StartUtc.AddMinutes(2 + rng.Next(9)),
                    });
                }
            production.OperatorShifts.AddRange(rows);
            await production.SaveChangesAsync(ct);
            log.LogWarning("Demo operators: {Count} shift sign-ons added", rows.Count);
        }

        if (!await production.Rejections.AnyAsync(x => x.PlantId == plant.Id, ct))
            await ConvertRejectsAsync(production, plant.Id, machines, defs, history, now, log, ct);

        // Without SAP, jobs are started by the operator on the floor: the SAP orders still waiting in the queue go.
        if (!sp.GetRequiredService<IOptions<SapOptions>>().Value.Enabled)
        {
            var gone = await production.Orders.Where(x => x.PlantId == plant.Id && x.Status == OrderStatuses.Released).ExecuteDeleteAsync(ct);
            if (gone > 0) log.LogWarning("Demo without SAP: {Count} queued SAP orders removed; operators start jobs on the floor", gone);
        }
    }

    /// <summary>
    /// A simulated operator puts the machine's next component on it: a new job, numbered as the app numbers jobs,
    /// sized for 6 to 12 hours at that component's cycle time.
    /// </summary>
    internal static async Task StartNextJobAsync(ProductionDbContext db, Plant plant, Machine m, DateTime now, CancellationToken ct)
    {
        var comps = await db.Components.AsNoTracking().Where(c => c.MachineId == m.Id).OrderBy(c => c.Material).ToListAsync(ct);
        if (comps.Count == 0) return;
        var last = await db.Orders.AsNoTracking().Where(o => o.MachineId == m.Id && o.ActualStartUtc != null).OrderByDescending(o => o.ActualStartUtc).FirstOrDefaultAsync(ct);
        var i = last is null ? 0 : (comps.FindIndex(c => c.Material == last.Material) + 1) % comps.Count;
        var c = comps[i];
        var prefix = $"J{TimeZoneInfo.ConvertTimeFromUtc(now, plant.ResolveTimeZone()):yyMMdd}-";
        var taken = await db.Orders.Where(o => o.OrderNumber.StartsWith(prefix)).Select(o => o.OrderNumber).ToListAsync(ct);
        var n = taken.Select(t => int.TryParse(t[prefix.Length..], out var k) ? k : 0).DefaultIfEmpty(0).Max() + 1;
        var hours = 6 + (m.MachineNumber * 7 + now.DayOfYear) % 7;
        var profile = await db.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.MachineId == m.Id, ct);
        db.Orders.Add(new ProductionOrder
        {
            OrderNumber = $"{prefix}{n:000}", PlantId = plant.Id, Material = c.Material, MaterialDescription = c.Description,
            WorkCenter = profile?.WorkCenter ?? m.DisplayName, MachineId = m.Id, PlannedQuantity = (int)Math.Round(hours * 3600 / c.CycleSeconds / 10) * 10,
            StandardCycleSeconds = c.CycleSeconds, PlannedStartUtc = now, PlannedEndUtc = now.AddHours(hours), Status = OrderStatuses.Running,
            ActualStartUtc = now, SyncedUtc = now,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Turns the rejects the history recorded as machine counts into rejections entered by hand, one per machine, shift and job,
    /// as an operator would enter them. The totals do not change: each count row becomes good and the entry's own row moves the parts back.
    /// </summary>
    private static async Task ConvertRejectsAsync(ProductionDbContext db, Guid plantId, List<Machine> machines, Dictionary<string, DemoMachine> defs,
        List<ShiftInstance> shifts, DateTime now, ILogger log, CancellationToken ct)
    {
        var ids = machines.Select(m => m.Id).ToList();
        var rejectRows = await db.Counts.AsNoTracking().Where(c => ids.Contains(c.MachineId) && c.Reject > 0 && c.RejectionId == null).ToListAsync(ct);
        if (rejectRows.Count == 0) return;
        var orders = (await db.Orders.AsNoTracking().Where(o => o.MachineId != null && ids.Contains(o.MachineId.Value) && o.ActualStartUtc != null).ToListAsync(ct))
            .ToLookup(o => o.MachineId!.Value);
        var names = machines.ToDictionary(m => m.Id, m => m.DisplayName);
        var rng = new Random(2633);
        var entries = new List<(RejectionEntry Entry, List<long> Rows)>();
        foreach (var g in rejectRows.GroupBy(c => (c.MachineId, Shift: shifts.FirstOrDefault(s => s.Contains(c.TimestampUtc)),
                     Order: orders[c.MachineId].FirstOrDefault(o => o.ActualStartUtc <= c.TimestampUtc && c.TimestampUtc < (o.ActualEndUtc ?? now)))))
        {
            if (g.Key.Shift is null || !defs.TryGetValue(names[g.Key.MachineId], out var d)) continue;
            var s = g.Key.Shift;
            var at = g.Max(c => c.TimestampUtc);
            var reason = ReasonFor(d, rng);
            var entered = at.AddMinutes(5 + rng.Next(40));
            if (entered > s.EndUtc.AddMinutes(20)) entered = s.EndUtc.AddMinutes(-rng.Next(1, 15));
            if (entered > now) entered = now;
            entries.Add((new RejectionEntry
            {
                PlantId = plantId, MachineId = g.Key.MachineId, OrderNumber = g.Key.Order?.OrderNumber, Material = g.Key.Order?.Material,
                ShiftDate = s.Date, ShiftCode = s.Code, AttributedUtc = at, Quantity = g.Sum(c => c.Reject), ReasonCode = reason,
                Disposition = rng.NextDouble() < 0.82 ? Dispositions.Scrap : Dispositions.Rework, Remarks = Remark(reason, rng),
                EnteredByName = OperatorFor(d.Name, s.Date, s.Code), EnteredUtc = entered,
            }, g.Select(c => c.Id).ToList()));
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Rejections.AddRange(entries.Select(e => e.Entry));
        await db.SaveChangesAsync(ct);
        var all = rejectRows.Select(c => c.Id).ToList();
        foreach (var chunk in all.Chunk(2000))
            await db.Counts.Where(c => chunk.Contains(c.Id)).ExecuteUpdateAsync(u => u.SetProperty(c => c.Good, c => c.Good + c.Reject).SetProperty(c => c.Reject, 0), ct);
        db.Counts.AddRange(entries.Select(e => new ProductionCount
        {
            MachineId = e.Entry.MachineId, TimestampUtc = e.Entry.AttributedUtc, Good = -e.Entry.Quantity, Reject = e.Entry.Quantity, RejectionId = e.Entry.Id,
        }));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
        log.LogWarning("Demo rejections: {Rows} rejected parts from the machine counts entered by hand as {Entries} entries", rejectRows.Sum(r => r.Reject), entries.Count);
    }
}

/// <summary>
/// Simulated operators in the running shift: each crew signs on to its machines at the start of the shift and enters the
/// parts it rejected twice a shift. The machines in Demo:ChecksLeftOpen get no simulated rejections, so the presenter enters one.
/// </summary>
public sealed class DemoFloorOperators(IServiceScopeFactory scopes, IOptions<DemoOptions> demo, TimeProvider clock, ILogger<DemoFloorOperators> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!demo.Value.Simulator) return;
        try { await Task.Delay(TimeSpan.FromSeconds(25), clock, stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await TickAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Demo operators tick failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(60), clock, stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var sp = scope.ServiceProvider;
        var platform = sp.GetRequiredService<PlatformDbContext>();
        var db = sp.GetRequiredService<ProductionDbContext>();
        var monitoring = sp.GetRequiredService<MonitoringDbContext>();
        var plant = await platform.Plants.AsNoTracking().FirstOrDefaultAsync(p => p.Code == demo.Value.PlantCode, ct);
        if (plant is null || !await db.RejectReasons.AnyAsync(ct)) return;
        var now = clock.GetUtcNow().UtcDateTime;
        var shifts = await db.Shifts.AsNoTracking().Where(s => s.PlantId == plant.Id).ToListAsync(ct);
        var s = ShiftCalendar.At(shifts, now, plant.ResolveTimeZone());
        if (s is null) return;
        var machines = await monitoring.Machines.AsNoTracking().Where(m => m.PlantId == plant.Id).ToListAsync(ct);
        var defs = DemoPlant.Machines.ToDictionary(d => d.Name);
        var leftOpen = new HashSet<string>(demo.Value.ChecksLeftOpen ?? [], StringComparer.OrdinalIgnoreCase);

        // A machine whose job is finished gets its next component (without SAP nobody else starts one).
        if (!sp.GetRequiredService<IOptions<SapOptions>>().Value.Enabled)
            foreach (var m in machines)
                if (!await db.Orders.AnyAsync(o => o.MachineId == m.Id && o.Status == OrderStatuses.Running, ct))
                    await DemoJobs.StartNextJobAsync(db, plant, m, now, ct);

        // Sign-on at the start of the shift.
        var signed = await db.OperatorShifts.Where(o => o.PlantId == plant.Id && o.ShiftDate == s.Date && o.ShiftCode == s.Code).Select(o => o.MachineId).ToListAsync(ct);
        foreach (var m in machines.Where(m => !signed.Contains(m.Id)))
        {
            var at = s.StartUtc.AddMinutes(2 + Stable($"{s.Date}{s.Code}{m.MachineNumber}") % 9);
            if (at <= now)
                db.OperatorShifts.Add(new OperatorShift { PlantId = plant.Id, MachineId = m.Id, ShiftDate = s.Date, ShiftCode = s.Code, OperatorName = DemoJobs.OperatorFor(m.DisplayName, s.Date, s.Code), SignedOnUtc = at });
        }
        await db.SaveChangesAsync(ct);

        // Rejections: entered about 3 hours and 7 hours into the shift, for what was rejected so far.
        foreach (var m in machines)
        {
            if (!defs.TryGetValue(m.DisplayName, out var d) || leftOpen.Contains(d.Name)) continue;
            var rate = d.Weakness == "quality" ? 0.028 : d.Kind == MachineKinds.Conventional ? 0.016 : 0.009;
            foreach (var (slot, hours) in new[] { (1, 3.0), (2, 7.2) })
            {
                var h = Stable($"{s.Date}{s.Code}{m.MachineNumber}{slot}");
                var at = s.StartUtc.AddHours(hours).AddMinutes(h % 40);
                if (at > now || at >= s.EndUtc) continue;
                // A slot is recognised by its exact moment, so it is entered once.
                if (await db.Rejections.AnyAsync(r => r.MachineId == m.Id && r.AttributedUtc == at, ct)) continue;
                var made = await db.Counts.Where(c => c.MachineId == m.Id && c.RejectionId == null && c.TimestampUtc >= s.StartUtc && c.TimestampUtc < at).SumAsync(c => c.Good + c.Reject, ct);
                var already = await db.Rejections.Where(r => r.MachineId == m.Id && r.ShiftDate == s.Date && r.ShiftCode == s.Code).SumAsync(r => r.Quantity, ct);
                var qty = (int)Math.Round(made * rate * (0.6 + (h % 9) / 10.0)) - already;
                var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.MachineId == m.Id && o.ActualStartUtc <= at && (o.ActualEndUtc == null || o.ActualEndUtc > at), ct);
                var rng = new Random((int)h);
                var reason = DemoJobs.ReasonFor(d, rng);
                if (qty < 1) continue;
                var e = new RejectionEntry
                {
                    PlantId = plant.Id, MachineId = m.Id, OrderNumber = order?.OrderNumber, Material = order?.Material, ShiftDate = s.Date, ShiftCode = s.Code,
                    AttributedUtc = at, Quantity = qty, ReasonCode = reason, Disposition = rng.NextDouble() < 0.82 ? Dispositions.Scrap : Dispositions.Rework,
                    Remarks = DemoJobs.Remark(reason, rng), EnteredByName = DemoJobs.OperatorFor(d.Name, s.Date, s.Code), EnteredUtc = at,
                };
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                db.Rejections.Add(e);
                await db.SaveChangesAsync(ct);
                db.Counts.Add(new ProductionCount { MachineId = m.Id, TimestampUtc = at, Good = -qty, Reject = qty, RejectionId = e.Id });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                logger.LogInformation("Demo operator entered {Qty} rejected on {Machine}", qty, d.Name);
            }
        }
    }

    private static uint Stable(string s)
    {
        var h = 2166136261u;
        foreach (var c in s) h = (h ^ c) * 16777619u;
        return h;
    }
}
