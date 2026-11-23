using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Organisation;

namespace PlantDigitalization.Demo;

/// <summary>Creates the demo plant once, on an empty demo database: organisation, machines, boards, users and history.</summary>
public static class DemoSeeder
{
    public static async Task SeedAsync(IServiceProvider sp, CancellationToken ct = default)
    {
        var o = sp.GetRequiredService<IOptions<DemoOptions>>().Value;
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Demo");
        var platform = sp.GetRequiredService<PlatformDbContext>();
        var monitoring = sp.GetRequiredService<MonitoringDbContext>();
        var production = sp.GetRequiredService<ProductionDbContext>();
        var store = sp.GetRequiredService<SapMockStore>();
        var dataSource = sp.GetRequiredService<NpgsqlDataSource>();
        var clock = sp.GetRequiredService<TimeProvider>();

        await store.EnsureSchemaAsync(ct);
        if (await platform.Plants.AnyAsync(p => p.Code == o.PlantCode, ct)) return;
        log.LogWarning("Seeding demo plant {Code} with {Days} days of history…", o.PlantCode, o.HistoryDays);
        var now = clock.GetUtcNow().UtcDateTime;

        // ---- organisation
        var plant = new Plant { Code = o.PlantCode, Name = o.PlantName, TimeZone = o.TimeZone, CreatedUtc = now };
        var lines = new Dictionary<string, Line>();
        foreach (var group in DemoPlant.Lines.GroupBy(l => l.Section))
        {
            var section = new Section { Name = group.Key, SortOrder = plant.Sections.Count + 1 };
            foreach (var l in group)
            {
                var line = new Line { Code = l.Code, Name = l.Line, SortOrder = section.Lines.Count + 1 };
                section.Lines.Add(line);
                lines[l.Code] = line;
            }
            plant.Sections.Add(section);
        }
        platform.Plants.Add(plant);
        await platform.SaveChangesAsync(ct);

        // ---- machines with a three-lamp tower each, and the two hall boards
        var machines = new List<(DemoMachine Def, Machine Entity)>();
        foreach (var d in DemoPlant.Machines)
        {
            var m = new Machine
            {
                PlantId = plant.Id, LineId = lines[d.Line].Id, MachineNumber = d.Number, DisplayName = d.Name, SortOrder = d.Number,
                CreatedUtc = now, UpdatedUtc = now,
            };
            m.Lamps.Add(new MachineLamp { Position = 1, Color = LampColors.Red, Signal = LampSignals.Stopped, Topic = $"{d.Prefix}/lamp1/status" });
            m.Lamps.Add(new MachineLamp { Position = 2, Color = LampColors.Amber, Signal = LampSignals.Warning, Topic = $"{d.Prefix}/lamp2/status" });
            m.Lamps.Add(new MachineLamp { Position = 3, Color = LampColors.Green, Signal = LampSignals.Running, Topic = $"{d.Prefix}/lamp3/status" });
            monitoring.Machines.Add(m);
            machines.Add((d, m));
        }
        var boards = new[] { ("Gear Cutting", 0, true), ("Machining", 1, false) }.Select(b => new FloorLayout
        {
            PlantId = plant.Id, Name = b.Item1 + " Hall", Rows = 3, Columns = 6, SortOrder = b.Item2, IsDefault = b.Item3, UpdatedUtc = now,
        }).ToList();
        foreach (var (d, m) in machines)
            boards.First(b => b.Name.StartsWith(d.Board)).Cells.Add(new FloorLayoutCell { Row = d.Row, Column = d.Column, MachineId = m.Id });
        boards[0].Cells.Add(new FloorLayoutCell { Row = 2, Column = 0, Label = "Heat treatment →" });
        boards[1].Cells.Add(new FloorLayoutCell { Row = 2, Column = 0, Label = "Blanks from stores" });
        boards[1].Cells.Add(new FloorLayoutCell { Row = 2, Column = 3, Label = "To gear cutting →" });
        monitoring.Layouts.AddRange(boards);
        await monitoring.SaveChangesAsync(ct);

        // ---- production master data
        foreach (var (d, m) in machines)
            production.Profiles.Add(new MachineProfile
            {
                MachineId = m.Id, Kind = d.Kind, Process = d.Process, Model = d.Model, SignalSource = d.Signal, WorkCenter = d.WorkCenter, StandardCycleSeconds = d.CycleSeconds,
            });
        var shifts = DemoPlant.Shifts(plant.Id);
        production.Shifts.AddRange(shifts);
        foreach (var r in DemoPlant.Reasons)
            if (!await production.Reasons.AnyAsync(x => x.Code == r.Code, ct)) production.Reasons.Add(r);
        await production.SaveChangesAsync(ct);

        // ---- people
        await UsersAsync(sp, plant.Id, machines.Select(x => (x.Def, x.Entity)).ToList(), o, now, log, ct);

        // ---- history
        var tz = plant.ResolveTimeZone();
        var start = now.AddDays(-o.HistoryDays);
        var g = HistoryGenerator.Run(machines.Select(x => (x.Def, x.Entity.Id)).ToList(), shifts, tz, start, now, seed: 2611);

        await using (var conn = await dataSource.OpenConnectionAsync(ct))
        {
            await using (var w = await conn.BeginBinaryImportAsync("COPY monitoring.machine_status_events (machine_id, light_color, is_on, timestamp_utc) FROM STDIN (FORMAT BINARY)", ct))
            {
                foreach (var e in g.Lamps.OrderBy(e => e.At))
                {
                    await w.StartRowAsync(ct);
                    await w.WriteAsync(e.MachineId, NpgsqlDbType.Uuid, ct);
                    await w.WriteAsync(e.Channel, NpgsqlDbType.Varchar, ct);
                    await w.WriteAsync(e.On, NpgsqlDbType.Boolean, ct);
                    await w.WriteAsync(e.At, NpgsqlDbType.TimestampTz, ct);
                }
                await w.CompleteAsync(ct);
            }
            await using (var w = await conn.BeginBinaryImportAsync("COPY monitoring.machine_connectivity_events (machine_id, is_online, timestamp_utc, last_seen_utc) FROM STDIN (FORMAT BINARY)", ct))
            {
                foreach (var e in g.Links.OrderBy(e => e.At))
                {
                    await w.StartRowAsync(ct);
                    await w.WriteAsync(e.MachineId, NpgsqlDbType.Uuid, ct);
                    await w.WriteAsync(e.Online, NpgsqlDbType.Boolean, ct);
                    await w.WriteAsync(e.At, NpgsqlDbType.TimestampTz, ct);
                    await w.WriteAsync(e.LastSeen, NpgsqlDbType.TimestampTz, ct);
                }
                await w.CompleteAsync(ct);
            }
            await using (var w = await conn.BeginBinaryImportAsync("COPY production.production_counts (machine_id, timestamp_utc, good, reject) FROM STDIN (FORMAT BINARY)", ct))
            {
                foreach (var c in g.Counts.OrderBy(c => c.At))
                {
                    await w.StartRowAsync(ct);
                    await w.WriteAsync(c.MachineId, NpgsqlDbType.Uuid, ct);
                    await w.WriteAsync(c.At, NpgsqlDbType.TimestampTz, ct);
                    await w.WriteAsync(c.Good, NpgsqlDbType.Integer, ct);
                    await w.WriteAsync(c.Reject, NpgsqlDbType.Integer, ct);
                }
                await w.CompleteAsync(ct);
            }
            await using (var w = await conn.BeginBinaryImportAsync("COPY production.downtime_entries (machine_id, stop_start_utc, reason_code, comment, entered_by_name, entered_utc) FROM STDIN (FORMAT BINARY)", ct))
            {
                foreach (var r in g.Reasons.GroupBy(r => (r.MachineId, r.StopStart)).Select(x => x.First()))
                {
                    await w.StartRowAsync(ct);
                    await w.WriteAsync(r.MachineId, NpgsqlDbType.Uuid, ct);
                    await w.WriteAsync(r.StopStart, NpgsqlDbType.TimestampTz, ct);
                    await w.WriteAsync(r.Code, NpgsqlDbType.Varchar, ct);
                    if (r.Comment is null) await w.WriteNullAsync(ct); else await w.WriteAsync(r.Comment, NpgsqlDbType.Varchar, ct);
                    await w.WriteAsync(r.By, NpgsqlDbType.Varchar, ct);
                    await w.WriteAsync(r.At, NpgsqlDbType.TimestampTz, ct);
                }
                await w.CompleteAsync(ct);
            }
        }

        // ---- orders: started ones are on the floor already; the rest wait in SAP until the next pull
        var sapPlant = o.SapPlant;
        var started = g.Orders.Where(x => x.ActualStart is not null).ToList();
        foreach (var x in started)
            production.Orders.Add(new ProductionOrder
            {
                OrderNumber = x.Number, PlantId = plant.Id, Material = x.Material, MaterialDescription = DemoPlant.Materials[x.Material],
                WorkCenter = x.Def.WorkCenter, MachineId = x.MachineId, PlannedQuantity = x.Quantity, StandardCycleSeconds = x.Def.CycleSeconds,
                PlannedStartUtc = x.PlannedStart, PlannedEndUtc = x.PlannedEnd, ActualStartUtc = x.ActualStart, ActualEndUtc = x.ActualEnd,
                Status = x.ActualEnd is null ? OrderStatuses.Running : OrderStatuses.Completed, SyncedUtc = x.PlannedStart.AddHours(-6) < now ? x.PlannedStart.AddHours(-6) : now,
            });
        await store.AddOrdersAsync(g.Orders.Select(x => new SapMockStore.MockOrder(x.Number, x.Material, DemoPlant.Materials[x.Material], x.Def.WorkCenter, x.Quantity,
            x.Def.CycleSeconds * 100 / 60, x.PlannedStart, x.PlannedEnd, true, x.ActualEnd is not null)), ct);

        // ---- confirmations already exchanged with SAP; the last finished shift is still to be posted, one was rejected
        var finished = g.Work.Values.Where(w => w.Shift.EndUtc <= now && w.Good + w.Reject > 0).OrderBy(w => w.Shift.StartUtc).ToList();
        var lastShift = finished.Count > 0 ? finished.Max(w => w.Shift.StartUtc) : DateTime.MinValue;
        var failedOne = finished.Where(w => w.Shift.StartUtc == lastShift).Select(w => w.Order.Number).FirstOrDefault();
        var yields = new Dictionary<string, (int Yield, int Scrap)>();
        foreach (var w in finished)
        {
            var x = w.Order;
            var from = x.ActualStart > w.Shift.StartUtc ? x.ActualStart.Value : w.Shift.StartUtc;
            var to = x.ActualEnd is { } e && e < w.Shift.EndUtc ? e : w.Shift.EndUtc;
            var final = x.ActualEnd is { } end && end <= w.Shift.EndUtc;
            var conf = new SapConfirmation
            {
                OrderNumber = x.Number, MachineId = x.MachineId, WorkCenter = x.Def.WorkCenter, FromUtc = from, ToUtc = to, Yield = w.Good, Scrap = w.Reject,
                RunMinutes = Math.Round(w.RunMinutes, 1), DowntimeMinutes = Math.Round(Math.Max(0, (to - from).TotalMinutes - w.RunMinutes), 1),
                FinalConfirmation = final, CreatedUtc = w.Shift.EndUtc.AddMinutes(2),
            };
            if (w.Shift.StartUtc == lastShift)
            {
                if (x.Number == failedOne)
                {
                    conf.Status = ConfirmationStatuses.Failed;
                    conf.Attempts = 1;
                    conf.Message = $"400: Order {x.Number} is currently being processed by user PLANNER01";
                    await store.LockAsync(x.Number, TimeSpan.FromMinutes(20), "PLANNER01", ct);
                }
            }
            else
            {
                var posted = w.Shift.EndUtc.AddMinutes(10);
                var count = await store.AddConfirmationAsync(x.Number, "0010", w.Good, w.Reject, "PC", from, to, conf.RunMinutes, final,
                    $"{x.Def.WorkCenter} {from:dd.MM HH:mm}-{to:HH:mm}", posted, ct);
                conf.Status = ConfirmationStatuses.Posted;
                conf.Attempts = 1;
                conf.PostedUtc = posted;
                conf.SapReference = $"{SapMockStore.GroupOf(x.Number)}/{count}";
                var y = yields.GetValueOrDefault(x.Number);
                yields[x.Number] = (y.Yield + w.Good, y.Scrap + w.Reject);
            }
            production.Confirmations.Add(conf);
        }
        foreach (var order in production.Orders.Local)
            if (yields.TryGetValue(order.OrderNumber, out var y)) { order.ConfirmedYield = y.Yield; order.ConfirmedScrap = y.Scrap; }

        // ---- the integration log of the last day
        for (var h = 24; h >= 1; h--)
        {
            var at = now.AddHours(-h).AddMinutes(-7);
            production.IntegrationRuns.Add(new IntegrationRun
            {
                Kind = "orders-pull", Trigger = "scheduled", StartedUtc = at, FinishedUtc = at.AddSeconds(2), Status = "ok", Items = 18 + h % 5,
                Message = $"{18 + h % 5} orders read from SAP S/4HANA: {(h % 8 == 0 ? 2 : 0)} new, {18 + h % 5 - (h % 8 == 0 ? 2 : 0)} updated.",
            });
        }
        foreach (var s in finished.Select(w => w.Shift).DistinctBy(s => s.StartUtc).Where(s => s.EndUtc > now.AddDays(-1) && s.StartUtc != lastShift))
        {
            var n = finished.Count(w => w.Shift.StartUtc == s.StartUtc);
            production.IntegrationRuns.Add(new IntegrationRun
            {
                Kind = "confirmations-post", Trigger = "scheduled", StartedUtc = s.EndUtc.AddMinutes(10), FinishedUtc = s.EndUtc.AddMinutes(10).AddSeconds(4),
                Status = "ok", Items = n, Message = $"{n} new from finished shifts; {n} posted.",
            });
        }
        await production.SaveChangesAsync(ct);
        log.LogWarning("Demo plant seeded: {Machines} machines, {Events} lamp events, {Counts} count rows, {Stops} reasons, {Orders} orders, {Conf} confirmations",
            machines.Count, g.Lamps.Count, g.Counts.Count, g.Reasons.Count, started.Count, finished.Count);
    }

    private static async Task UsersAsync(IServiceProvider sp, Guid plantId, List<(DemoMachine Def, Machine Entity)> machines, DemoOptions o, DateTime now, ILogger log, CancellationToken ct)
    {
        if (o.UserPassword.Length < 10) { log.LogWarning("Demo:UserPassword is not set (10+ characters); demo users were not created."); return; }
        var users = sp.GetRequiredService<UserManager<AppUser>>();
        var platform = sp.GetRequiredService<PlatformDbContext>();
        var monitoring = sp.GetRequiredService<MonitoringDbContext>();
        var people = new (string User, string Name, string Role, string[] Machines)[]
        {
            ("admin", "Plant Administrator", Roles.PlantAdmin, []),
            ("supervisor", "Rajinder Singh", Roles.Supervisor, []),
            ("operator1", "Gurpreet Singh", Roles.Operator, ["HOB-01", "HOB-02", "HOB-03", "HOB-04", "SHP-01", "SHP-02"]),
            ("operator2", "Ramesh Kumar", Roles.Operator, ["TRN-01", "TRN-02", "TRN-03", "VMC-01", "VMC-02"]),
        };
        foreach (var p in people)
        {
            if (await users.FindByNameAsync(p.User) is not null) continue;
            var user = new AppUser { UserName = p.User, DisplayName = p.Name, EmailConfirmed = true, CreatedUtc = now, MustChangePassword = false };
            var result = await users.CreateAsync(user, o.UserPassword);
            if (!result.Succeeded) { log.LogError("Demo user {User}: {Errors}", p.User, string.Join("; ", result.Errors.Select(e => e.Description))); continue; }
            platform.RoleAssignments.Add(new UserRoleAssignment { UserId = user.Id, RoleKey = p.Role, PlantId = plantId, CreatedUtc = now });
            foreach (var name in p.Machines)
                monitoring.MachineAssignments.Add(new UserMachineAssignment { UserId = user.Id, MachineId = machines.First(m => m.Def.Name == name).Entity.Id });
        }
        await platform.SaveChangesAsync(ct);
        await monitoring.SaveChangesAsync(ct);
    }
}
