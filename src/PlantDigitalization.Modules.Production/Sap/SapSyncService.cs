using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Oee;
using PlantDigitalization.Modules.Production.Shifts;
using PlantDigitalization.Platform.Data;

namespace PlantDigitalization.Modules.Production.Sap;

public static class IntegrationKinds
{
    public const string OrdersPull = "orders-pull";
    public const string ConfirmationsPost = "confirmations-post";
}

/// <summary>
/// The SAP exchange. Released production orders are pulled on a schedule and routed to machines by
/// work centre. When a shift ends, each machine's good and scrap parts per order, with its run time,
/// become a confirmation that is posted to SAP; a failed post is retried and stays visible in the log.
/// </summary>
public sealed class SapSyncService(IServiceScopeFactory scopes, IOptions<SapOptions> options, TimeProvider clock, ILogger<SapSyncService> logger) : BackgroundService
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        try { await Task.Delay(TimeSpan.FromSeconds(20), clock, stoppingToken); } catch (OperationCanceledException) { return; }

        var lastOrders = DateTime.MinValue;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        do
        {
            var now = clock.GetUtcNow().UtcDateTime;
            try
            {
                if (now - lastOrders >= TimeSpan.FromMinutes(Math.Max(1, options.Value.OrderSyncMinutes)))
                {
                    await PullOrdersAsync("scheduled", stoppingToken);
                    lastOrders = now;
                }
                if (now.Minute % Math.Max(1, options.Value.ConfirmationMinutes) == 0)
                    await PostConfirmationsAsync("scheduled", stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "SAP synchronisation failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task<IntegrationRun> RunAsync(string kind, string trigger, Func<IServiceProvider, IntegrationRun, Task> work, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ProductionDbContext>();
            var run = new IntegrationRun { Kind = kind, Trigger = trigger, StartedUtc = clock.GetUtcNow().UtcDateTime, Status = "running" };
            try
            {
                await work(scope.ServiceProvider, run);
                if (run.Status == "running") run.Status = "ok";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                run.Status = "failed";
                run.Message = ex.Message.Length > 900 ? ex.Message[..900] : ex.Message;
                logger.LogWarning(ex, "SAP {Kind} failed", kind);
            }
            run.FinishedUtc = clock.GetUtcNow().UtcDateTime;
            db.IntegrationRuns.Add(run);
            await db.SaveChangesAsync(ct);
            return run;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Reads released orders from SAP and adds or updates them here. Orders already running keep their floor data.</summary>
    public Task<IntegrationRun> PullOrdersAsync(string trigger, CancellationToken ct) => RunAsync(IntegrationKinds.OrdersPull, trigger, async (sp, run) =>
    {
        var o = options.Value;
        var db = sp.GetRequiredService<ProductionDbContext>();
        var platform = sp.GetRequiredService<PlatformDbContext>();
        var plant = await platform.Plants.AsNoTracking().FirstOrDefaultAsync(p => p.Code == o.LinkedPlantCode, ct)
            ?? throw new InvalidOperationException($"Sap:LinkedPlantCode '{o.LinkedPlantCode}' matches no plant.");
        var now = clock.GetUtcNow().UtcDateTime;
        var orders = await sp.GetRequiredService<SapClient>().GetOrdersAsync(now.AddDays(-3), now.AddDays(o.LookAheadDays), ct);

        var machinesByWc = await db.Profiles.AsNoTracking().Where(p => p.WorkCenter != null).ToDictionaryAsync(p => p.WorkCenter!, p => p.MachineId, ct);
        int added = 0, updated = 0, skipped = 0;
        foreach (var s in orders)
        {
            if (!s.Released) { skipped++; continue; }
            var existing = await db.Orders.FirstOrDefaultAsync(x => x.OrderNumber == s.OrderNumber, ct);
            if (existing is null)
            {
                existing = new ProductionOrder { OrderNumber = s.OrderNumber, PlantId = plant.Id, Status = OrderStatuses.Released };
                db.Orders.Add(existing);
                added++;
            }
            else updated++;

            existing.Operation = s.Operation;
            existing.Material = s.Material;
            existing.MaterialDescription = s.MaterialDescription;
            existing.WorkCenter = s.WorkCenter;
            existing.PlannedQuantity = s.PlannedQuantity;
            existing.Unit = string.IsNullOrEmpty(s.Unit) ? "PC" : s.Unit;
            existing.StandardCycleSeconds = s.StandardCycleSeconds;
            existing.PlannedStartUtc = s.PlannedStartUtc;
            existing.PlannedEndUtc = s.PlannedEndUtc;
            existing.SyncedUtc = now;
            if (existing.Status == OrderStatuses.Released) existing.MachineId = machinesByWc.GetValueOrDefault(s.WorkCenter);
        }
        await db.SaveChangesAsync(ct);
        run.Items = added + updated;
        run.Message = $"{orders.Count} orders read from {o.SystemName}: {added} new, {updated} updated{(skipped > 0 ? $", {skipped} not released" : "")}.";
    }, ct);

    /// <summary>Turns finished shifts into confirmations, then posts every queued or failed one.</summary>
    public Task<IntegrationRun> PostConfirmationsAsync(string trigger, CancellationToken ct) => RunAsync(IntegrationKinds.ConfirmationsPost, trigger, async (sp, run) =>
    {
        var db = sp.GetRequiredService<ProductionDbContext>();
        var created = await BuildConfirmationsAsync(sp, ct);
        var client = sp.GetRequiredService<SapClient>();
        var due = await db.Confirmations.Where(c => c.Status != ConfirmationStatuses.Posted && c.Attempts < 5).OrderBy(c => c.ToUtc).Take(200).ToListAsync(ct);
        int ok = 0, failed = 0;
        foreach (var c in due)
        {
            var order = await db.Orders.FirstOrDefaultAsync(o => o.OrderNumber == c.OrderNumber, ct);
            c.Attempts++;
            var result = await client.PostConfirmationAsync(new SapConfirmationRequest(c.OrderNumber, c.Operation, c.Yield, c.Scrap, order?.Unit ?? "PC",
                c.FromUtc, c.ToUtc, c.RunMinutes, c.FinalConfirmation, $"{c.WorkCenter} {c.FromUtc:dd.MM HH:mm}-{c.ToUtc:HH:mm}"), ct);
            if (result.Ok)
            {
                c.Status = ConfirmationStatuses.Posted;
                c.SapReference = result.Reference;
                c.PostedUtc = clock.GetUtcNow().UtcDateTime;
                c.Message = null;
                if (order is not null) { order.ConfirmedYield += c.Yield; order.ConfirmedScrap += c.Scrap; }
                ok++;
            }
            else
            {
                c.Status = ConfirmationStatuses.Failed;
                c.Message = result.Message;
                failed++;
            }
        }
        await db.SaveChangesAsync(ct);
        run.Items = ok;
        run.Status = failed == 0 ? "ok" : ok > 0 ? "partial" : "failed";
        run.Message = $"{created} new from finished shifts; {ok} posted{(failed > 0 ? $", {failed} rejected by SAP" : "")}.";
    }, ct);

    /// <summary>One confirmation per machine, order and finished shift with output; created once.</summary>
    private async Task<int> BuildConfirmationsAsync(IServiceProvider sp, CancellationToken ct)
    {
        var o = options.Value;
        var db = sp.GetRequiredService<ProductionDbContext>();
        var platform = sp.GetRequiredService<PlatformDbContext>();
        var monitoring = sp.GetRequiredService<MonitoringDbContext>();
        var plant = await platform.Plants.AsNoTracking().FirstOrDefaultAsync(p => p.Code == o.LinkedPlantCode, ct);
        if (plant is null) return 0;
        var tz = plant.ResolveTimeZone();
        var now = clock.GetUtcNow().UtcDateTime;
        var defs = await db.Shifts.AsNoTracking().Where(s => s.PlantId == plant.Id).ToListAsync(ct);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, tz));
        var finished = ShiftCalendar.Between(defs, today.AddDays(-2), today, tz).Where(s => s.EndUtc <= now).ToList();
        if (finished.Count == 0) return 0;

        var start = finished.Min(s => s.StartUtc);
        var end = finished.Max(s => s.EndUtc);
        var orders = await db.Orders.AsNoTracking().Where(x => x.MachineId != null && x.ActualStartUtc != null && x.ActualStartUtc < end
            && (x.ActualEndUtc == null || x.ActualEndUtc > start)).ToListAsync(ct);
        if (orders.Count == 0) return 0;

        var machineIds = orders.Select(x => x.MachineId!.Value).Distinct().ToList();
        var existing = (await db.Confirmations.AsNoTracking().Where(c => c.FromUtc >= start).Select(c => new { c.OrderNumber, c.MachineId, c.FromUtc }).ToListAsync(ct))
            .Select(c => (c.OrderNumber, c.MachineId, c.FromUtc)).ToHashSet();
        var counts = (await db.Counts.AsNoTracking().Where(c => machineIds.Contains(c.MachineId) && c.TimestampUtc >= start && c.TimestampUtc < end).ToListAsync(ct)).ToLookup(c => c.MachineId);
        var segments = await new TimelineLoader(monitoring, sp.GetRequiredService<IOptions<MachineMonitoring.Engine.MonitoringOptions>>())
            .LoadAsync(machineIds, start.AddHours(-12), end, end, ct);

        var created = 0;
        foreach (var shift in finished)
            foreach (var order in orders)
            {
                var mid = order.MachineId!.Value;
                var from = order.ActualStartUtc!.Value > shift.StartUtc ? order.ActualStartUtc.Value : shift.StartUtc;
                var to = order.ActualEndUtc is { } e && e < shift.EndUtc ? e : shift.EndUtc;
                if (to <= from || existing.Contains((order.OrderNumber, mid, from))) continue;
                var mine = counts[mid].Where(c => c.TimestampUtc >= from && c.TimestampUtc < to).ToList();
                if (mine.Sum(c => c.Good + c.Reject) == 0) continue;

                var ctx = new MachineContext { MachineId = mid, DefaultCycleSeconds = order.StandardCycleSeconds, Orders = [order], PlannedStopStarts = new HashSet<DateTime>() };
                var f = OeeMath.ForWindow(from, to, shift.BreakStartUtc, shift.BreakEndUtc, to, now, segments[mid], mine, ctx);
                db.Confirmations.Add(new SapConfirmation
                {
                    OrderNumber = order.OrderNumber, Operation = order.Operation, MachineId = mid, WorkCenter = order.WorkCenter,
                    FromUtc = from, ToUtc = to, Yield = f.Good, Scrap = f.Reject,
                    RunMinutes = Math.Round(f.RunMinutes, 1), DowntimeMinutes = Math.Round(f.DowntimeMinutes, 1),
                    FinalConfirmation = order.Status == OrderStatuses.Completed && order.ActualEndUtc <= shift.EndUtc,
                    CreatedUtc = now,
                });
                created++;
            }
        await db.SaveChangesAsync(ct);
        return created;
    }
}
