using PlantDigitalization.Modules.MachineMonitoring.Domain;

namespace PlantDigitalization.Modules.MachineMonitoring.Engine;

/// <summary>What one input did to one machine, for the caller to persist and broadcast.</summary>
public sealed record StateChange(
    MachineState Snapshot,
    IReadOnlyList<MachineStatusEvent> LampEvents,
    MachineConnectivityEvent? Connectivity,
    MachineHeartbeat? Heartbeat,
    bool StatusChanged);

/// <summary>
/// The machine status rules, as pure in-memory logic with an injected clock so
/// every rule is unit-tested. Ported from the original ProductionLightStore:
/// every message is proof of life, only genuine changes go to history, blinks
/// are toggles closer together than the blink gap, heartbeats reconcile missed
/// lamp changes, and a machine is offline when nothing is heard for longer than
/// the threshold. Not thread-safe by design: the ingestion loop is the only caller.
/// </summary>
public sealed class StateEngine(MonitoringOptions options, TimeProvider clock)
{
    private readonly Dictionary<Guid, MachineState> _states = new();

    public IReadOnlyCollection<MachineState> States => _states.Values;

    public void Load(IEnumerable<MachineState> snapshots)
    {
        foreach (var s in snapshots) _states[s.MachineId] = s;
    }

    public void Forget(Guid machineId) => _states.Remove(machineId);

    public MachineState? Get(Guid machineId) => _states.GetValueOrDefault(machineId);

    /// <summary>
    /// Switches off every channel the machine no longer has a lamp for, so a lamp removed
    /// in machine set-up cannot hold the status. Each switch-off is recorded, keeping the
    /// history consistent with what the board shows. Null when nothing changed.
    /// </summary>
    public StateChange? Configure(Guid machineId, IReadOnlySet<string> channels)
    {
        if (!_states.TryGetValue(machineId, out var state)) return null;
        var now = Now();
        var events = new List<MachineStatusEvent>();

        foreach (var channel in SignalChannels.All.Where(c => !channels.Contains(c)))
        {
            var lamp = state.Lamp(channel);
            if (!lamp.IsOn && !lamp.IsBlinking) continue;
            if (lamp.IsOn) events.Add(new MachineStatusEvent { MachineId = machineId, LightColor = channel, IsOn = false, TimestampUtc = now });
            lamp.IsOn = false;
            lamp.IsBlinking = false;
            lamp.RecentToggleCount = 0;
            lamp.LastToggleUtc = now;
        }

        var statusChanged = UpdateStatus(state, now);
        if (events.Count == 0 && !statusChanged) return null;
        state.UpdatedUtc = now;
        return new StateChange(state.Clone(), events, null, null, statusChanged);
    }

    public StateChange ApplyLamp(Guid machineId, string channel, bool isOn)
    {
        var now = Now();
        var state = GetOrCreate(machineId);
        var lamp = state.Lamp(channel);
        var events = new List<MachineStatusEvent>();

        // Always: a repeat of the same value is proof of life as much as a change.
        lamp.LastMessageUtc = now;

        if (lamp.IsOn != isOn)
        {
            var gap = lamp.LastToggleUtc is null ? TimeSpan.MaxValue : now - lamp.LastToggleUtc.Value;
            lamp.RecentToggleCount = gap <= options.BlinkGap ? lamp.RecentToggleCount + 1 : 1;
            lamp.IsBlinking = lamp.RecentToggleCount >= options.MinTogglesForBlink;
            lamp.IsOn = isOn;
            lamp.LastToggleUtc = now;
            events.Add(new MachineStatusEvent { MachineId = machineId, LightColor = channel, IsOn = isOn, TimestampUtc = now });
        }

        var cameOnline = MarkOnline(state, now);
        var statusChanged = UpdateStatus(state, now);
        state.UpdatedUtc = now;
        return new StateChange(state.Clone(), events, cameOnline, null, statusChanged);
    }

    public StateChange ApplyHeartbeat(Guid machineId, HeartbeatReading r)
    {
        var now = Now();
        var state = GetOrCreate(machineId);
        var corrections = new List<MachineStatusEvent>();

        void Reconcile(string channel, bool? reported, bool? blinking)
        {
            var lamp = state.Lamp(channel);
            lamp.LastMessageUtc = now;
            if (reported is bool on && lamp.IsOn != on)
            {
                // A change we missed while disconnected. Timestamped when we learned of it,
                // the best a once-a-minute beat allows, so the hour maths does not lose it.
                lamp.IsOn = on;
                lamp.LastToggleUtc = now;
                lamp.RecentToggleCount = 1;
                corrections.Add(new MachineStatusEvent { MachineId = machineId, LightColor = channel, IsOn = on, TimestampUtc = now });
            }
            if (blinking is bool b) lamp.IsBlinking = b;
        }

        Reconcile(SignalChannels.Stop, r.Red, r.RedBlinking);
        Reconcile(SignalChannels.Warning, r.Yellow, r.YellowBlinking);
        Reconcile(SignalChannels.Run, r.Green, r.GreenBlinking);

        state.LastHeartbeatUtc = now;
        state.UptimeSeconds = r.UptimeSeconds ?? state.UptimeSeconds;
        state.WifiRssi = r.WifiRssi ?? state.WifiRssi;
        state.Firmware = r.Firmware ?? state.Firmware;
        state.IpAddress = r.IpAddress ?? state.IpAddress;

        var cameOnline = MarkOnline(state, now);
        var statusChanged = UpdateStatus(state, now);
        state.UpdatedUtc = now;

        var beat = new MachineHeartbeat
        {
            MachineId = machineId, TimestampUtc = now,
            UptimeSeconds = r.UptimeSeconds, WifiRssi = r.WifiRssi, Firmware = r.Firmware, IpAddress = r.IpAddress,
            RedOn = r.Red, YellowOn = r.Yellow, GreenOn = r.Green,
            RedBlinking = r.RedBlinking, YellowBlinking = r.YellowBlinking, GreenBlinking = r.GreenBlinking,
        };

        return new StateChange(state.Clone(), corrections, cameOnline, beat, statusChanged);
    }

    /// <summary>Settles finished blinks, refreshes per-lamp staleness and detects machines that went quiet.</summary>
    public IReadOnlyList<StateChange> Tick()
    {
        var now = Now();
        var changes = new List<StateChange>();

        foreach (var state in _states.Values)
        {
            var changed = false;
            foreach (var lamp in new[] { state.Red, state.Yellow, state.Green })
            {
                if (lamp.IsBlinking && lamp.LastToggleUtc is { } t && now - t > options.BlinkGap)
                {
                    lamp.IsBlinking = false;
                    lamp.RecentToggleCount = 0;
                    changed = true;
                }

                var stale = lamp.IsStale(options.OfflineThreshold, now);
                if (stale != lamp.IsOfflineCached) { lamp.IsOfflineCached = stale; changed = true; }
            }

            MachineConnectivityEvent? wentOffline = null;
            if (!state.IsOffline && IsQuiet(state, now))
            {
                state.IsOffline = true;
                changed = true;
                wentOffline = new MachineConnectivityEvent
                {
                    MachineId = state.MachineId, IsOnline = false, TimestampUtc = now,
                    LastSeenUtc = state.LastSeenUtc ?? now,
                };
            }

            var statusChanged = UpdateStatus(state, now);
            if (changed || statusChanged)
            {
                state.UpdatedUtc = now;
                changes.Add(new StateChange(state.Clone(), Array.Empty<MachineStatusEvent>(), wentOffline, null, statusChanged));
            }
        }

        return changes;
    }

    /// <summary>The board status: offline first, then the most urgent lamp lit.</summary>
    public static string StatusOf(bool isOffline, bool red, bool yellow, bool green) =>
        isOffline ? MachineStatuses.Offline
        : red ? MachineStatuses.Stopped
        : yellow ? MachineStatuses.Warning
        : green ? MachineStatuses.Running
        : MachineStatuses.Idle;

    public static bool IsQuiet(MachineState s, DateTime nowUtc, TimeSpan threshold) =>
        s.LastSeenUtc is not { } seen || nowUtc - seen > threshold;

    private bool IsQuiet(MachineState s, DateTime now) => IsQuiet(s, now, options.OfflineThreshold);

    private bool UpdateStatus(MachineState s, DateTime now)
    {
        var status = StatusOf(s.IsOffline, s.Red.IsOn, s.Yellow.IsOn, s.Green.IsOn);
        if (status == s.Status && s.StatusSinceUtc is not null) return false;

        s.Status = status;
        s.StatusSinceUtc = status == MachineStatuses.Offline ? s.LastSeenUtc ?? now : now;
        return true;
    }

    // Coming back online is recorded the instant a message arrives, not a tick later.
    private static MachineConnectivityEvent? MarkOnline(MachineState s, DateTime now)
    {
        if (!s.IsOffline) return null;
        s.IsOffline = false;
        return new MachineConnectivityEvent { MachineId = s.MachineId, IsOnline = true, TimestampUtc = now, LastSeenUtc = now };
    }

    private MachineState GetOrCreate(Guid machineId)
    {
        if (!_states.TryGetValue(machineId, out var s))
            _states[machineId] = s = new MachineState { MachineId = machineId, IsOffline = true, Status = MachineStatuses.Offline };
        return s;
    }

    // Microsecond precision, matching what PostgreSQL stores.
    private DateTime Now()
    {
        var t = clock.GetUtcNow().UtcDateTime;
        return new DateTime(t.Ticks - t.Ticks % 10, DateTimeKind.Utc);
    }
}
