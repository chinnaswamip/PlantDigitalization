using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.MachineMonitoring.Engine;

namespace PlantDigitalization.Modules.MachineMonitoring.Ingestion;

/// <summary>
/// Keeps raw heartbeats to the retention window. Lamp and connectivity history
/// are never purged here: every report depends on them.
/// </summary>
public sealed class HeartbeatRetentionService(
    StateStore store, IOptions<MonitoringOptions> options, TimeProvider clock, ILogger<HeartbeatRetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let start-up settle first, then run hourly.
        try { await Task.Delay(TimeSpan.FromMinutes(2), clock, stoppingToken); } catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        do
        {
            try
            {
                var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-Math.Max(1, options.Value.HeartbeatRetentionDays));
                var total = 0;
                int deleted;
                do
                {
                    deleted = await store.DeleteHeartbeatsOlderThanAsync(cutoff, 5000, stoppingToken);
                    total += deleted;
                } while (deleted > 0 && !stoppingToken.IsCancellationRequested);

                if (total > 0) logger.LogInformation("Removed {Count} heartbeats older than {Cutoff:u}", total, cutoff);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Heartbeat retention run failed");
            }
        } while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); } catch (OperationCanceledException) { return false; }
    }
}
