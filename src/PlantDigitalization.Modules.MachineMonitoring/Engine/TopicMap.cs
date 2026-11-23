using PlantDigitalization.Modules.MachineMonitoring.Domain;

namespace PlantDigitalization.Modules.MachineMonitoring.Engine;

/// <summary>
/// Routes MQTT topics to machines. Built once per configuration load so each
/// message is a dictionary lookup. Every lamp names its own topic and signal; a
/// heartbeat topic is only honoured when it belongs to the same controller as the lamps.
/// </summary>
public sealed class TopicMap
{
    private readonly Dictionary<string, (Guid MachineId, string Channel)> _lamps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Guid> _heartbeats = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Guid> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(Guid, string), string> _slots = new();
    private readonly Dictionary<Guid, HashSet<string>> _channels = new();
    private readonly List<string> _warnings = new();

    public IReadOnlyList<string> Warnings => _warnings;
    public IEnumerable<string> AllTopics => _lamps.Keys.Concat(_heartbeats.Keys);
    public int LampTopicCount => _lamps.Count;
    public int HeartbeatTopicCount => _heartbeats.Count;

    public static TopicMap Build(IEnumerable<Machine> machines)
    {
        var map = new TopicMap();
        foreach (var m in machines.Where(m => m.IsActive).OrderBy(m => m.SortOrder)) map.Add(m);
        return map;
    }

    private void Add(Machine m)
    {
        string? deviceId = null, prefix = null;
        var channels = _channels[m.Id] = new HashSet<string>(StringComparer.Ordinal);

        foreach (var lamp in m.Lamps.OrderBy(l => l.Position))
        {
            if (string.IsNullOrWhiteSpace(lamp.Topic)) continue;
            var channel = LampSignals.Channel(lamp.Signal);
            if (!channels.Add(channel))
            {
                _warnings.Add($"Machine {m.MachineNumber}: two lamps mean '{lamp.Signal}'; lamp {lamp.Position} ignored.");
                continue;
            }
            if (!_lamps.TryAdd(lamp.Topic, (m.Id, channel)))
            {
                channels.Remove(channel);
                _warnings.Add($"Machine {m.MachineNumber}: topic '{lamp.Topic}' is already used by another lamp; ignored.");
                continue;
            }

            if (TryParseDeviceTopic(lamp.Topic, out var p, out var id, out var slot))
            {
                deviceId ??= id;
                prefix ??= p;
                if (slot is not null) _slots[(m.Id, channel)] = slot;
            }
        }

        if (deviceId is null || prefix is null)
        {
            _warnings.Add($"Machine {m.MachineNumber} ({m.DisplayName}) has no usable lamp topic, so it can have no heartbeat either.");
            return;
        }

        _devices[deviceId] = m.Id;
        _heartbeats[ResolveHeartbeatTopic(m, deviceId, prefix)] = m.Id;
    }

    private string ResolveHeartbeatTopic(Machine m, string deviceId, string prefix)
    {
        var derived = $"{prefix}/heartbeat";
        if (string.IsNullOrWhiteSpace(m.HeartbeatTopic)) return derived;

        if (TryParseDeviceTopic(m.HeartbeatTopic, out _, out var configuredDevice, out _) &&
            string.Equals(configuredDevice, deviceId, StringComparison.OrdinalIgnoreCase))
            return m.HeartbeatTopic;

        _warnings.Add($"Machine {m.MachineNumber}: heartbeat topic '{m.HeartbeatTopic}' belongs to another controller; using '{derived}'.");
        return derived;
    }

    /// <summary>"tracium/MC0005/lamp1/status" gives prefix "tracium/MC0005", device "MC0005", slot "lamp1".</summary>
    public static bool TryParseDeviceTopic(string topic, out string prefix, out string deviceId, out string? lampSlot)
    {
        prefix = ""; deviceId = ""; lampSlot = null;
        var s = topic.Split('/');
        if (s.Length < 2 || s[0].Length == 0 || s[1].Length == 0) return false;

        prefix = $"{s[0]}/{s[1]}";
        deviceId = s[1];
        if (s.Length >= 3 && s[2].StartsWith("lamp", StringComparison.OrdinalIgnoreCase)) lampSlot = s[2].ToLowerInvariant();
        return true;
    }

    public bool TryResolveLamp(string topic, out Guid machineId, out string channel)
    {
        if (_lamps.TryGetValue(topic, out var r)) { machineId = r.MachineId; channel = r.Channel; return true; }
        machineId = Guid.Empty; channel = ""; return false;
    }

    public bool TryResolveHeartbeat(string topic, out Guid machineId) => _heartbeats.TryGetValue(topic, out machineId);

    public bool TryResolveDevice(string deviceId, out Guid machineId) => _devices.TryGetValue(deviceId, out machineId);

    /// <summary>The signal channels this machine has a lamp for.</summary>
    public IReadOnlySet<string> ChannelsOf(Guid machineId) =>
        _channels.TryGetValue(machineId, out var c) ? c : new HashSet<string>();

    /// <summary>
    /// Which "lampN" field of a heartbeat carries this channel, read from the lamp's topic.
    /// Null when the machine has no lamp for it, so a spare controller input is never read.
    /// </summary>
    public string? LampSlot(Guid machineId, string channel) => _slots.GetValueOrDefault((machineId, channel));
}
