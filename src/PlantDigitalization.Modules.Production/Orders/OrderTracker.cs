using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Domain;

namespace PlantDigitalization.Modules.Production.Orders;

/// <summary>
/// Keeps each work centre's order queue moving: an order whose planned quantity of good parts is made is
/// completed, and the next released order for that work centre starts. Supervisors can also start and
/// complete orders by hand; this only does what the counts already prove.
/// </summary>
public sealed class OrderTracker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<OrderTracker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30), clock);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await AdvanceAsync(scope.ServiceProvider.GetRequiredService<ProductionDbContext>(), clock.GetUtcNow().UtcDateTime, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Order tracking failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public static async Task<int> AdvanceAsync(ProductionDbContext db, DateTime now, CancellationToken ct)
    {
        var changes = 0;
        var profiles = await db.Profiles.Where(p => p.WorkCenter != null).ToListAsync(ct);
        foreach (var p in profiles)
        {
            var running = await db.Orders.Where(o => o.MachineId == p.MachineId && o.Status == OrderStatuses.Running).OrderBy(o => o.ActualStartUtc).ToListAsync(ct);
            foreach (var o in running)
            {
                var good = await db.Counts.Where(c => c.MachineId == p.MachineId && c.TimestampUtc >= o.ActualStartUtc).SumAsync(c => c.Good, ct);
                if (good < o.PlannedQuantity) continue;
                o.Status = OrderStatuses.Completed;
                o.ActualEndUtc = now;
                changes++;
            }

            if (running.Any(o => o.Status == OrderStatuses.Running)) continue;
            var next = await db.Orders.Where(o => o.WorkCenter == p.WorkCenter && o.Status == OrderStatuses.Released)
                .OrderBy(o => o.PlannedStartUtc).FirstOrDefaultAsync(ct);
            if (next is null || next.PlannedStartUtc > now.AddHours(24)) continue;
            next.Status = OrderStatuses.Running;
            next.MachineId = p.MachineId;
            next.ActualStartUtc = now;
            changes++;
        }
        if (changes > 0) await db.SaveChangesAsync(ct);
        return changes;
    }
}
