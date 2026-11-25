using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MQTTnet;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.Production;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Shifts;
using PlantDigitalization.Platform.Data;

namespace PlantDigitalization.Demo;

/// <summary>
/// Plays the shop floor for the demo. Each machine publishes its lamps, heartbeat and part counts to the
/// MQTT broker exactly as a Tracium IoT panel or the CNC edge gateway does, so everything on screen comes
/// through the real ingestion path. Stops happen more often than in life, so a short demo sees some;
/// operators give a reason to most of them a few minutes later, and the rest are left for the presenter.
/// </summary>
public sealed class MachineSimulator(
    IServiceScopeFactory scopes,
    IOptions<DemoOptions> demo,
    IOptions<MqttOptions> mqtt,
    TimeProvider clock,
    ILogger<MachineSimulator> logger) : BackgroundService
{
    /// <summary>Running time between stops, against the history's: a demo should see stops within minutes.</summary>
    private const double StopFrequency = 3.5;

    private readonly SemaphoreSlim _publish = new(1, 1);
    private IMqttClient? _client;

    private sealed class Lamps
    {
        public bool Red, Amber, Green;
        public DateTime Booted;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!demo.Value.Simulator || string.IsNullOrWhiteSpace(mqtt.Value.Host)) return;
        try { await Task.Delay(TimeSpan.FromSeconds(12), clock, stoppingToken); } catch (OperationCanceledException) { return; }

        Guid plantId;
        Dictionary<string, Guid> ids;
        List<ShiftDefinition> shifts;
        TimeZoneInfo tz;
        using (var scope = scopes.CreateScope())
        {
            var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var plant = await platform.Plants.AsNoTracking().FirstOrDefaultAsync(p => p.Code == demo.Value.PlantCode, stoppingToken);
            if (plant is null) { logger.LogWarning("Demo plant not found; simulator idle."); return; }
            plantId = plant.Id;
            tz = plant.ResolveTimeZone();
            ids = await scope.ServiceProvider.GetRequiredService<MonitoringDbContext>().Machines.AsNoTracking()
                .Where(m => m.PlantId == plantId).ToDictionaryAsync(m => m.DisplayName, m => m.Id, stoppingToken);
            shifts = await scope.ServiceProvider.GetRequiredService<ProductionDbContext>().Shifts.AsNoTracking().Where(s => s.PlantId == plantId).ToListAsync(stoppingToken);
        }

        var factory = new MqttClientFactory();
        _client = factory.CreateMqttClient();
        var o = mqtt.Value;
        while (!stoppingToken.IsCancellationRequested && !_client.IsConnected)
        {
            try
            {
                var b = new MqttClientOptionsBuilder().WithTcpServer(o.Host, o.Port).WithClientId($"tracium-demo-floor-{Guid.NewGuid():N}"[..40]);
                if (!string.IsNullOrEmpty(o.Username)) b = b.WithCredentials(o.Username, o.Password);
                if (o.UseTls) b = b.WithTlsOptions(t => { t.UseTls(); if (o.AllowUntrustedCertificate) t.WithCertificateValidationHandler(_ => true); });
                await _client.ConnectAsync(b.Build(), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Demo simulator cannot reach MQTT yet ({Message})", ex.Message);
                try { await Task.Delay(TimeSpan.FromSeconds(10), clock, stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }
        var live = new HashSet<string>(demo.Value.LiveMachines ?? [], StringComparer.OrdinalIgnoreCase);
        var simulated = DemoPlant.Machines.Where(m => ids.ContainsKey(m.Name) && !live.Contains(m.Name)).ToList();
        logger.LogInformation("Demo floor simulator running for {Count} machines; left to real devices: {Live}",
            simulated.Count, live.Count == 0 ? "none" : string.Join(", ", live));

        var tasks = simulated
            .Select(m => MachineAsync(m, ids[m.Name], shifts, tz, new Random(Environment.TickCount ^ m.Number * 7919), stoppingToken)).ToList();
        try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { }
        try { await _client.DisconnectAsync(); } catch { /* shutting down */ }
    }

    private async Task Publish(string topic, string payload, CancellationToken ct)
    {
        await _publish.WaitAsync(ct);
        try
        {
            if (_client is { IsConnected: false }) await _client.ReconnectAsync(ct);
            await _client!.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload)
                .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce).Build(), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Publish to {Topic} failed", topic); }
        finally { _publish.Release(); }
    }

    private Task Lamp(DemoMachine m, int slot, bool on, CancellationToken ct) => Publish($"{m.Prefix}/lamp{slot}/status", on ? "LAMP_ON" : "LAMP_OFF", ct);

    private async Task Set(DemoMachine m, Lamps s, bool red, bool amber, bool green, CancellationToken ct)
    {
        if (s.Red != red) { s.Red = red; await Lamp(m, 1, red, ct); }
        if (s.Amber != amber) { s.Amber = amber; await Lamp(m, 2, amber, ct); }
        if (s.Green != green) { s.Green = green; await Lamp(m, 3, green, ct); }
    }

    private Task Heartbeat(DemoMachine m, Lamps s, Random r, CancellationToken ct)
    {
        string On(bool v) => v ? "ON" : "OFF";
        var uptime = (long)(clock.GetUtcNow().UtcDateTime - s.Booted).TotalSeconds;
        var rssi = m.Kind == MachineKinds.Cnc ? r.Next(-58, -44) : r.Next(-71, -52);
        return Publish($"{m.Prefix}/heartbeat",
            $"machine_id={m.Device},uptime={uptime},wifi_rssi={rssi},firmware=2.3.3,ip=10.20.{(m.Number < 10 ? 1 : 2)}.{20 + m.Number}," +
            $"lamp1={On(s.Red)},lamp2={On(s.Amber)},lamp3={On(s.Green)},blink1=NO,blink2=NO,blink3=NO", ct);
    }

    private async Task MachineAsync(DemoMachine m, Guid machineId, List<ShiftDefinition> shifts, TimeZoneInfo tz, Random r, CancellationToken ct)
    {
        var s = new Lamps { Booted = clock.GetUtcNow().UtcDateTime.AddHours(-r.Next(20, 300)), Red = true, Amber = true, Green = false };
        await Set(m, s, false, false, true, ct);
        await Heartbeat(m, s, r, ct);
        var beat = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(55 + r.Next(10)), clock, ct); } catch (OperationCanceledException) { return; }
                await Heartbeat(m, s, r, ct);
            }
        }, ct);

        string? order = await RunningOrderAsync(machineId, ct);
        while (!ct.IsCancellationRequested)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var shift = ShiftCalendar.At(shifts, now, tz);
            if (shift is not null && now >= shift.BreakStartUtc && now < shift.BreakEndUtc)
            {
                await Set(m, s, false, false, false, ct);
                await Wait(shift.BreakEndUtc - now + TimeSpan.FromSeconds(r.Next(20, 240)), ct);
                await Set(m, s, false, false, true, ct);
                continue;
            }

            // A new order on this machine starts with a changeover.
            var current = await RunningOrderAsync(machineId, ct);
            if (current != order && order is not null && current is not null)
            {
                order = current;
                await StopAsync(m, machineId, s, TimeSpan.FromMinutes(r.Next(6, 14)), "SETUP", "Changeover to new part", 1.0, r, ct);
                continue;
            }
            order = current;

            // Run, making parts at the machine's pace, until the next stop or the break.
            var runFor = TimeSpan.FromMinutes(-Math.Log(1 - r.NextDouble()) * m.MtbfMinutes / StopFrequency + 1);
            var until = now + runFor;
            if (shift is not null && shift.BreakStartUtc > now && shift.BreakStartUtc < until) until = shift.BreakStartUtc;
            var warnAt = r.NextDouble() < 0.15 ? now + TimeSpan.FromTicks((long)(runFor.Ticks * r.NextDouble())) : DateTime.MaxValue;
            var cycle = m.CycleSeconds / m.Pace;
            var rejectRate = m.Weakness == "quality" ? 0.028 : m.Kind == MachineKinds.Conventional ? 0.016 : 0.009;
            while (clock.GetUtcNow().UtcDateTime < until && !ct.IsCancellationRequested)
            {
                var wait = TimeSpan.FromSeconds(cycle * (0.95 + r.NextDouble() * 0.17));
                var left = until - clock.GetUtcNow().UtcDateTime;
                if (wait > left) { await Wait(left, ct); break; }
                await Wait(wait, ct);
                // At GNA rejects are entered by hand against the job; the machine counts every part it makes.
                var reject = !demo.Value.ManualRejects && r.NextDouble() < rejectRate;
                await Publish($"{m.Prefix}/count", reject ? "good=0,reject=1" : "good=1,reject=0", ct);
                if (clock.GetUtcNow().UtcDateTime >= warnAt)
                {
                    warnAt = DateTime.MaxValue;
                    await Set(m, s, false, true, true, ct);
                    _ = Task.Run(async () => { await Wait(TimeSpan.FromSeconds(r.Next(40, 150)), ct); await Set(m, s, s.Red, false, s.Green, ct); }, ct);
                }
            }
            if (ct.IsCancellationRequested) break;
            var after = clock.GetUtcNow().UtcDateTime;
            if (shift is not null && after >= shift.BreakStartUtc && after < shift.BreakEndUtc) continue;

            var (code, minutes) = NextStop(m, r);
            var comment = code is not null && DemoPlant.Comments.TryGetValue(code, out var cs) && r.NextDouble() < 0.5 ? cs[r.Next(cs.Length)] : null;
            await StopAsync(m, machineId, s, TimeSpan.FromMinutes(minutes), code, comment, 0.6, r, ct);
        }
        await beat;
    }

    private static (string? Code, double Minutes) NextStop(DemoMachine m, Random r)
    {
        var x = r.NextDouble();
        var w = m.Weakness;
        if (x < 0.3) return (null, 0.5 + r.NextDouble() * 1.2);
        if (x < 0.7)
        {
            var code = new[] { "TOOL", "QC-WAIT", "OPR", "MAT", "CRANE" }[r.Next(5)];
            if (w == "quality" && r.NextDouble() < 0.5) code = "QC-WAIT";
            else if (w == "material" && r.NextDouble() < 0.5) code = "MAT";
            return (code, 2 + r.NextDouble() * 5);
        }
        if (x < 0.93) return (new[] { "TOOL", "SETUP", "MAT", "QC-WAIT", "QC-REWORK", "BRK-ELE" }[r.Next(6)], 6 + r.NextDouble() * 10);
        return (w == "breakdown" || r.NextDouble() < 0.5 ? "BRK-MEC" : "BRK-HYD", 12 + r.NextDouble() * 14);
    }

    private async Task StopAsync(DemoMachine m, Guid machineId, Lamps s, TimeSpan length, string? code, string? comment, double tagChance, Random r, CancellationToken ct)
    {
        await Set(m, s, true, false, false, ct);
        await Wait(length, ct);
        if (ct.IsCancellationRequested) return;
        await Set(m, s, false, false, true, ct);
        if (code is null || length.TotalMinutes < ProductionService.ReasonThresholdMinutes || r.NextDouble() > tagChance) return;

        // The operator records the reason a few minutes later, against the stop as the platform recorded it.
        _ = Task.Run(async () =>
        {
            await Wait(TimeSpan.FromMinutes(1 + r.NextDouble() * 5), ct);
            try
            {
                using var scope = scopes.CreateScope();
                var events = scope.ServiceProvider.GetRequiredService<MonitoringDbContext>().StatusEvents.AsNoTracking();
                var since = clock.GetUtcNow().UtcDateTime - length - TimeSpan.FromMinutes(10);
                var start = await events.Where(e => e.MachineId == machineId && e.LightColor == SignalChannels.Stop && e.IsOn && e.TimestampUtc >= since)
                    .OrderByDescending(e => e.TimestampUtc).Select(e => (DateTime?)e.TimestampUtc).FirstOrDefaultAsync(ct);
                if (start is null) return;
                await scope.ServiceProvider.GetRequiredService<ProductionService>()
                    .TagAsync(machineId, start.Value, code, comment, null, DemoPlant.Operators[r.Next(DemoPlant.Operators.Length)], ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Demo reason not recorded"); }
        }, ct);
    }

    private async Task<string?> RunningOrderAsync(Guid machineId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ProductionDbContext>().Orders.AsNoTracking()
            .Where(o => o.MachineId == machineId && o.Status == OrderStatuses.Running).Select(o => o.OrderNumber).FirstOrDefaultAsync(ct);
    }

    private async Task Wait(TimeSpan t, CancellationToken ct)
    {
        if (t <= TimeSpan.Zero) return;
        try { await Task.Delay(t, clock, ct); } catch (OperationCanceledException) { }
    }
}
