using System.Text;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MQTTnet;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.MachineMonitoring.Live;

namespace PlantDigitalization.Modules.MachineMonitoring.Ingestion;

/// <summary>
/// Receives controller messages and turns them into machine state. Every input,
/// whether an MQTT message, a timer tick or a configuration reload, goes through
/// one queue and is applied in order by a single loop, so the state engine needs
/// no locks and two messages for a machine can never race.
/// </summary>
public sealed class MqttIngestionService(
    IServiceScopeFactory scopes,
    StateStore store,
    IOptions<MqttOptions> mqttOptions,
    IOptions<MonitoringOptions> monitoringOptions,
    TimeProvider clock,
    ILogger<MqttIngestionService> logger) : BackgroundService, INotificationHandler
{
    private abstract record Input;
    private sealed record Message(string Topic, string Payload) : Input;
    private sealed record Tick : Input;
    private sealed record Reload : Input;

    private readonly Channel<Input> _queue = Channel.CreateUnbounded<Input>(new UnboundedChannelOptions { SingleReader = true });
    private readonly StateEngine _engine = new(monitoringOptions.Value, clock);
    private readonly SemaphoreSlim _subscriptionLock = new(1, 1);
    private HashSet<string> _subscribed = new(StringComparer.Ordinal);
    private TopicMap _map = TopicMap.Build(Array.Empty<Domain.Machine>());
    private IMqttClient? _client;

    // Machine and topic changes made in the admin pages arrive here and reload the map without a restart.
    string INotificationHandler.Channel => NotificationChannels.MonitoringConfig;

    Task INotificationHandler.HandleAsync(string payload, CancellationToken ct)
    {
        if (payload == NotificationChannels.MachinesChanged) _queue.Writer.TryWrite(new Reload());
        return Task.CompletedTask;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = mqttOptions.Value;
        if (string.IsNullOrWhiteSpace(options.Host))
        {
            logger.LogError("Mqtt:Host is not configured; machine ingestion is not running.");
            return;
        }

        await LoadAsync(initial: true, stoppingToken);

        var factory = new MqttClientFactory();
        _client = factory.CreateMqttClient();
        _client.ApplicationMessageReceivedAsync += e =>
        {
            var payload = e.ApplicationMessage.Payload.Length > 0
                ? Encoding.UTF8.GetString(e.ApplicationMessage.Payload).Trim()
                : "";
            _queue.Writer.TryWrite(new Message(e.ApplicationMessage.Topic, payload));
            return Task.CompletedTask;
        };
        _client.DisconnectedAsync += e =>
        {
            if (!stoppingToken.IsCancellationRequested)
                logger.LogWarning("MQTT disconnected ({Reason}); the watchdog will reconnect.", e.Reason);
            return Task.CompletedTask;
        };

        var processor = ProcessAsync(stoppingToken);
        var ticker = TickAsync(stoppingToken);
        var watchdog = WatchConnectionAsync(factory, stoppingToken);

        await Task.WhenAll(processor, ticker, watchdog);

        if (_client.IsConnected)
        {
            try { await _client.DisconnectAsync(); } catch { /* shutting down */ }
        }
    }

    private async Task WatchConnectionAsync(MqttClientFactory factory, CancellationToken ct)
    {
        var o = mqttOptions.Value;
        while (!ct.IsCancellationRequested)
        {
            if (!_client!.IsConnected)
            {
                try
                {
                    var builder = new MqttClientOptionsBuilder()
                        .WithTcpServer(o.Host, o.Port)
                        .WithClientId(ClientId(o.ClientIdPrefix))
                        .WithCleanSession();
                    if (!string.IsNullOrEmpty(o.Username)) builder = builder.WithCredentials(o.Username, o.Password);
                    if (o.UseTls)
                    {
                        builder = builder.WithTlsOptions(t =>
                        {
                            t.UseTls();
                            if (o.AllowUntrustedCertificate) t.WithCertificateValidationHandler(_ => true);
                        });
                    }

                    await _client.ConnectAsync(builder.Build(), ct);
                    await _subscriptionLock.WaitAsync(ct);
                    try
                    {
                        _subscribed.Clear();
                        await SubscribeAsync(factory, _map.AllTopics.ToList(), ct);
                    }
                    finally { _subscriptionLock.Release(); }

                    logger.LogInformation("MQTT connected to {Host}:{Port} (TLS {Tls}), subscribed to {Count} topics",
                        o.Host, o.Port, o.UseTls, _subscribed.Count);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "MQTT connection to {Host}:{Port} failed; retrying in {Delay}s", o.Host, o.Port, o.ReconnectDelaySeconds);
                }
            }

            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, o.ReconnectDelaySeconds)), clock, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private static string ClientId(string prefix)
    {
        var id = $"{prefix}-{Guid.NewGuid():N}";
        return id.Length <= 64 ? id : id[..64];
    }

    private async Task SubscribeAsync(MqttClientFactory factory, IReadOnlyCollection<string> topics, CancellationToken ct)
    {
        foreach (var chunk in topics.Chunk(100))
        {
            var b = factory.CreateSubscribeOptionsBuilder();
            foreach (var t in chunk) b.WithTopicFilter(f => f.WithTopic(t).WithAtLeastOnceQoS());
            await _client!.SubscribeAsync(b.Build(), ct);
            foreach (var t in chunk) _subscribed.Add(t);
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, monitoringOptions.Value.TickSeconds)), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(ct)) _queue.Writer.TryWrite(new Tick());
        }
        catch (OperationCanceledException) { }
    }

    private async Task ProcessAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var input in _queue.Reader.ReadAllAsync(ct))
            {
                try
                {
                    switch (input)
                    {
                        case Message m: await HandleMessageAsync(m, ct); break;
                        case Tick: foreach (var change in _engine.Tick()) await SaveAsync(change, ct); break;
                        case Reload: await LoadAsync(initial: false, ct); break;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Failed to process {Input}", input.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task HandleMessageAsync(Message m, CancellationToken ct)
    {
        // Heartbeats first: they share the machine's prefix but carry key=value fields, not LAMP_ON/LAMP_OFF.
        if (_map.TryResolveHeartbeat(m.Topic, out var heartbeatMachine))
        {
            var fields = HeartbeatParser.ParseFields(m.Payload);
            if (fields.Count == 0)
            {
                logger.LogWarning("Heartbeat on {Topic} had no readable fields: '{Payload}'", m.Topic, m.Payload);
                return;
            }

            // The controller stamps its own id, which outranks the topic table.
            if (fields.TryGetValue("machine_id", out var deviceId) && !string.IsNullOrWhiteSpace(deviceId))
            {
                if (!_map.TryResolveDevice(deviceId, out var named))
                {
                    logger.LogWarning("Heartbeat on {Topic} reports machine_id={Device}, which matches no machine; ignored.", m.Topic, deviceId);
                    return;
                }
                if (named != heartbeatMachine)
                {
                    logger.LogWarning("Heartbeat on {Topic} names {Device}; crediting that machine. Check the machine's topics.", m.Topic, deviceId);
                    heartbeatMachine = named;
                }
            }

            var reading = HeartbeatParser.Read(fields,
                _map.LampSlot(heartbeatMachine, Domain.SignalChannels.Stop),
                _map.LampSlot(heartbeatMachine, Domain.SignalChannels.Warning),
                _map.LampSlot(heartbeatMachine, Domain.SignalChannels.Run));

            await SaveAsync(_engine.ApplyHeartbeat(heartbeatMachine, reading), ct);
            return;
        }

        if (!_map.TryResolveLamp(m.Topic, out var machineId, out var channel))
        {
            logger.LogDebug("Message on unmapped topic {Topic}", m.Topic);
            return;
        }

        if (HeartbeatParser.ReadLampPayload(m.Payload) is not bool isOn)
        {
            logger.LogWarning("Unrecognised payload '{Payload}' on {Topic}", m.Payload, m.Topic);
            return;
        }

        await SaveAsync(_engine.ApplyLamp(machineId, channel, isOn), ct);
    }

    private async Task SaveAsync(StateChange change, CancellationToken ct)
    {
        try { await store.SaveAsync(change, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The in-memory state stays correct; the next message or tick persists it again.
            logger.LogError(ex, "Could not persist state for machine {Machine}", change.Snapshot.MachineId);
        }
    }

    /// <summary>
    /// A machine already known to be offline whose connectivity history still ends "online" never had
    /// its going-offline recorded: imported from a system that stopped first, or lost in a crash. Reports
    /// would count it as watched ever since, so the record is closed where the controller was last heard.
    /// </summary>
    private async Task CloseOpenConnectivityAsync(MonitoringDbContext db, IReadOnlySet<Guid> machineIds, CancellationToken ct)
    {
        var ids = machineIds.ToList();
        var last = await db.ConnectivityEvents.AsNoTracking()
            .Where(c => ids.Contains(c.MachineId))
            .GroupBy(c => c.MachineId)
            .Select(g => g.OrderByDescending(c => c.TimestampUtc).ThenByDescending(c => c.Id).First())
            .ToListAsync(ct);

        var threshold = monitoringOptions.Value.OfflineThreshold;
        var added = 0;
        foreach (var open in last.Where(c => c.IsOnline))
        {
            if (_engine.Get(open.MachineId) is not { IsOffline: true } state) continue;
            var seen = state.LastSeenUtc is { } s && s >= open.TimestampUtc ? s : open.TimestampUtc;
            db.ConnectivityEvents.Add(new Domain.MachineConnectivityEvent
            {
                MachineId = open.MachineId, IsOnline = false, TimestampUtc = seen + threshold, LastSeenUtc = seen,
            });
            added++;
            logger.LogWarning("Machine {Machine} was offline with no offline record; closed its connectivity at {LastSeen:u}.", open.MachineId, seen);
        }
        if (added > 0) await db.SaveChangesAsync(ct);
    }

    private async Task LoadAsync(bool initial, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MonitoringDbContext>();
        var machines = await db.Machines.AsNoTracking().Include(m => m.Lamps).Where(m => m.IsActive).ToListAsync(ct);
        var map = TopicMap.Build(machines);
        foreach (var w in map.Warnings) logger.LogWarning("{Warning}", w);

        var activeIds = machines.Select(m => m.Id).ToHashSet();
        if (initial)
        {
            var states = await db.States.AsNoTracking().Where(s => activeIds.Contains(s.MachineId)).ToListAsync(ct);
            _engine.Load(states);
        }
        else
        {
            foreach (var gone in _engine.States.Select(s => s.MachineId).Where(id => !activeIds.Contains(id)).ToList()) _engine.Forget(gone);
            var missing = machines.Select(m => m.Id).Where(id => _engine.Get(id) is null).ToList();
            if (missing.Count > 0)
                _engine.Load(await db.States.AsNoTracking().Where(s => missing.Contains(s.MachineId)).ToListAsync(ct));
        }

        _map = map;
        // A lamp removed in machine set-up must not keep its last value on the board.
        foreach (var m in machines)
            if (_engine.Configure(m.Id, map.ChannelsOf(m.Id)) is { } change) await SaveAsync(change, ct);
        await CloseOpenConnectivityAsync(db, activeIds, ct);
        logger.LogInformation("Loaded {Machines} machines: {Lamps} lamp topics, {Beats} heartbeat topics", machines.Count, map.LampTopicCount, map.HeartbeatTopicCount);

        if (initial || _client is not { IsConnected: true }) return;

        await _subscriptionLock.WaitAsync(ct);
        try
        {
            var wanted = map.AllTopics.ToHashSet(StringComparer.Ordinal);
            var factory = new MqttClientFactory();
            var removed = _subscribed.Where(t => !wanted.Contains(t)).ToList();
            if (removed.Count > 0)
            {
                var u = factory.CreateUnsubscribeOptionsBuilder();
                foreach (var t in removed) u.WithTopicFilter(t);
                await _client.UnsubscribeAsync(u.Build(), ct);
                foreach (var t in removed) _subscribed.Remove(t);
            }
            var added = wanted.Where(t => !_subscribed.Contains(t)).ToList();
            if (added.Count > 0) await SubscribeAsync(factory, added, ct);
            logger.LogInformation("Subscriptions updated: +{Added} -{Removed}", added.Count, removed.Count);
        }
        finally { _subscriptionLock.Release(); }
    }
}
