using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MQTTnet;
using Npgsql;
using NpgsqlTypes;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.MachineMonitoring.Live;

namespace PlantDigitalization.Modules.Production.Counts;

/// <summary>
/// Receives part counts. A controller publishes them on "{prefix}/count" beside its lamp and heartbeat
/// topics, for example "tracium/MC0005/count". The same topic carries counts from a conventional
/// machine's part sensor and from a CNC controller read by the edge gateway (OPC UA, MTConnect, FOCAS).
/// Payloads: "good=1,reject=0", "PART", "REJECT", or a plain number of good parts.
/// </summary>
public sealed class CountIngestionService(
    IServiceScopeFactory scopes,
    NpgsqlDataSource dataSource,
    IOptions<MqttOptions> mqttOptions,
    TimeProvider clock,
    ILogger<CountIngestionService> logger) : BackgroundService, INotificationHandler
{
    public const string TopicFilter = "+/+/count";
    private Dictionary<string, Guid> _devices = new(StringComparer.Ordinal);
    private volatile bool _reload = true;

    string INotificationHandler.Channel => NotificationChannels.MonitoringConfig;

    Task INotificationHandler.HandleAsync(string payload, CancellationToken ct)
    {
        if (payload == NotificationChannels.MachinesChanged) _reload = true;
        return Task.CompletedTask;
    }

    public static (int Good, int Reject)? Parse(string payload)
    {
        var p = payload.Trim();
        if (p.Equals("PART", StringComparison.OrdinalIgnoreCase)) return (1, 0);
        if (p.Equals("REJECT", StringComparison.OrdinalIgnoreCase)) return (0, 1);
        if (int.TryParse(p, out var n)) return n is > 0 and < 100000 ? (n, 0) : null;

        int? good = null, reject = null;
        foreach (var part in p.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2 || !int.TryParse(kv[1].Trim(), out var v) || v < 0 || v > 100000) continue;
            if (kv[0].Trim().Equals("good", StringComparison.OrdinalIgnoreCase)) good = v;
            else if (kv[0].Trim().Equals("reject", StringComparison.OrdinalIgnoreCase)) reject = v;
        }
        return good is null && reject is null ? null : (good ?? 0, reject ?? 0);
    }

    private async Task LoadDevicesAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MonitoringDbContext>();
        var machines = await db.Machines.AsNoTracking().Include(m => m.Lamps).Where(m => m.IsActive).ToListAsync(ct);
        var map = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var m in machines)
            foreach (var lamp in m.Lamps.OrderBy(l => l.Position))
                if (TopicMap.TryParseDeviceTopic(lamp.Topic, out var prefix, out _, out _)) { map.TryAdd(prefix, m.Id); break; }
        _devices = map;
        _reload = false;
        logger.LogInformation("Part counting ready for {Count} machines on {Filter}", map.Count, TopicFilter);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = mqttOptions.Value;
        if (string.IsNullOrWhiteSpace(o.Host)) return;

        var factory = new MqttClientFactory();
        using var client = factory.CreateMqttClient();
        client.ApplicationMessageReceivedAsync += async e =>
        {
            try
            {
                if (_reload) await LoadDevicesAsync(stoppingToken);
                var topic = e.ApplicationMessage.Topic;
                var prefix = topic[..topic.LastIndexOf('/')];
                if (!_devices.TryGetValue(prefix, out var machineId)) return;
                var payload = e.ApplicationMessage.Payload.Length > 0 ? Encoding.UTF8.GetString(e.ApplicationMessage.Payload) : "";
                if (Parse(payload) is not { } parts) { logger.LogWarning("Unreadable count '{Payload}' on {Topic}", payload, topic); return; }

                await using var cmd = dataSource.CreateCommand(
                    "INSERT INTO production.production_counts (machine_id, timestamp_utc, good, reject) VALUES ($1, $2, $3, $4)");
                cmd.Parameters.Add(new NpgsqlParameter { Value = machineId });
                cmd.Parameters.Add(new NpgsqlParameter { Value = clock.GetUtcNow().UtcDateTime, NpgsqlDbType = NpgsqlDbType.TimestampTz });
                cmd.Parameters.Add(new NpgsqlParameter { Value = parts.Good });
                cmd.Parameters.Add(new NpgsqlParameter { Value = parts.Reject });
                await cmd.ExecuteNonQueryAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Could not record a part count");
            }
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!client.IsConnected)
                {
                    await LoadDevicesAsync(stoppingToken);
                    var b = new MqttClientOptionsBuilder().WithTcpServer(o.Host, o.Port)
                        .WithClientId($"{o.ClientIdPrefix}-counts-{Guid.NewGuid():N}"[..Math.Min(64, o.ClientIdPrefix.Length + 40)])
                        .WithCleanSession();
                    if (!string.IsNullOrEmpty(o.Username)) b = b.WithCredentials(o.Username, o.Password);
                    if (o.UseTls) b = b.WithTlsOptions(t => { t.UseTls(); if (o.AllowUntrustedCertificate) t.WithCertificateValidationHandler(_ => true); });
                    await client.ConnectAsync(b.Build(), stoppingToken);
                    await client.SubscribeAsync(factory.CreateSubscribeOptionsBuilder().WithTopicFilter(f => f.WithTopic(TopicFilter).WithAtLeastOnceQoS()).Build(), stoppingToken);
                    logger.LogInformation("Part counting subscribed to {Filter} on {Host}:{Port}", TopicFilter, o.Host, o.Port);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Part counting could not connect to MQTT; retrying"); }

            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, o.ReconnectDelaySeconds)), clock, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
