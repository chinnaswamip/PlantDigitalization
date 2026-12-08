using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace PlantDigitalization.Modules.MachineMonitoring.Live;

/// <summary>Receives PostgreSQL notifications. Each process registers the handlers it needs.</summary>
public interface INotificationHandler
{
    string Channel { get; }
    Task HandleAsync(string payload, CancellationToken ct);
}

/// <summary>Called after the listener reconnects, so a process can resynchronise anything it missed.</summary>
public interface INotificationResync
{
    Task ResyncAsync(CancellationToken ct);
}

/// <summary>
/// Holds one dedicated connection that LISTENs on every registered channel and
/// reconnects on its own if the database restarts. Notifications are handled one
/// at a time in arrival order, so updates for a machine can never overtake each
/// other. This is how the ingestion service tells the API what changed, with no
/// extra broker to run.
/// </summary>
public sealed class PgNotificationListener(
    NpgsqlDataSource dataSource,
    IEnumerable<INotificationHandler> handlers,
    IEnumerable<INotificationResync> resyncs,
    ILogger<PgNotificationListener> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var byChannel = handlers.GroupBy(h => h.Channel).ToDictionary(g => g.Key, g => g.ToList());
        if (byChannel.Count == 0) return;

        var queue = Channel.CreateUnbounded<(string Channel, string Payload)>(new UnboundedChannelOptions { SingleReader = true });
        var consumer = ConsumeAsync(queue.Reader, byChannel, stoppingToken);

        var first = true;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var conn = await dataSource.OpenConnectionAsync(stoppingToken);
                conn.Notification += (_, e) => queue.Writer.TryWrite((e.Channel, e.Payload));

                foreach (var channel in byChannel.Keys)
                {
                    // LISTEN takes an identifier, not a parameter. Channel names are code constants; this check
                    // guarantees the identifier can never carry anything else.
                    if (!System.Text.RegularExpressions.Regex.IsMatch(channel, "^[a-z_][a-z0-9_]{0,62}$"))
                        throw new InvalidOperationException($"Invalid notification channel name '{channel}'.");
#pragma warning disable CA2100 // Validated identifier above; LISTEN cannot be parameterised.
                    await using var cmd = new NpgsqlCommand($"LISTEN \"{channel}\"", conn);
#pragma warning restore CA2100
                    await cmd.ExecuteNonQueryAsync(stoppingToken);
                }

                logger.LogInformation("Listening for notifications on {Channels}", string.Join(", ", byChannel.Keys));
                if (!first)
                {
                    foreach (var r in resyncs)
                    {
                        try { await r.ResyncAsync(stoppingToken); }
                        catch (Exception ex) { logger.LogWarning(ex, "Resync after reconnect failed"); }
                    }
                }
                first = false;

                while (!stoppingToken.IsCancellationRequested) await conn.WaitAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Notification listener lost its connection; retrying in 5 seconds");
                try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }

        queue.Writer.TryComplete();
        await consumer;
    }

    private async Task ConsumeAsync(
        ChannelReader<(string Channel, string Payload)> reader,
        Dictionary<string, List<INotificationHandler>> byChannel,
        CancellationToken ct)
    {
        try
        {
            await foreach (var (channel, payload) in reader.ReadAllAsync(ct))
            {
                if (!byChannel.TryGetValue(channel, out var list)) continue;
                foreach (var h in list)
                {
                    try { await h.HandleAsync(payload, ct); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "Notification handler for {Channel} failed", channel);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
    }
}

public static class PgNotify
{
    public static async Task SendAsync(NpgsqlDataSource dataSource, string channel, string payload, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand("SELECT pg_notify($1, $2)");
        cmd.Parameters.AddWithValue(channel);
        cmd.Parameters.AddWithValue(payload);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
