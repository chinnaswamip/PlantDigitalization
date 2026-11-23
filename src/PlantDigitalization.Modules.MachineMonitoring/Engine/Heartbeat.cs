namespace PlantDigitalization.Modules.MachineMonitoring.Engine;

/// <summary>A parsed heartbeat. Null means "not reported", never "off".</summary>
public sealed record HeartbeatReading(
    string? DeviceId,
    bool? Red, bool? Yellow, bool? Green,
    bool? RedBlinking, bool? YellowBlinking, bool? GreenBlinking,
    long? UptimeSeconds, int? WifiRssi, string? Firmware, string? IpAddress);

/// <summary>
/// Parses the controller heartbeat, as published by firmware 2.3.3:
/// machine_id=MC0005,uptime=1266,wifi_rssi=-45,firmware=2.3.3,ip=192.168.1.6,lamp1=ON,lamp2=OFF,lamp3=OFF,blink1=NO,blink2=NO,blink3=NO
/// Unknown keys are ignored, so a firmware that adds a field cannot break ingestion.
/// </summary>
public static class HeartbeatParser
{
    public static Dictionary<string, string> ParseFields(string payload)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in payload.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var sep = part.IndexOf('=');
            if (sep <= 0) continue;
            var key = part[..sep].Trim();
            if (key.Length > 0) fields[key] = part[(sep + 1)..].Trim();
        }
        return fields;
    }

    /// <summary>Each slot is the "lampN" field carrying that signal channel, or null when the machine has no lamp for it.</summary>
    public static HeartbeatReading Read(Dictionary<string, string> f, string? redSlot, string? yellowSlot, string? greenSlot) => new(
        DeviceId: f.GetValueOrDefault("machine_id"),
        Red: Lamp(f, redSlot), Yellow: Lamp(f, yellowSlot), Green: Lamp(f, greenSlot),
        RedBlinking: Blink(f, redSlot), YellowBlinking: Blink(f, yellowSlot), GreenBlinking: Blink(f, greenSlot),
        UptimeSeconds: f.TryGetValue("uptime", out var u) && long.TryParse(u, out var uv) ? uv : null,
        WifiRssi: f.TryGetValue("wifi_rssi", out var r) && int.TryParse(r, out var rv) ? rv : null,
        Firmware: f.GetValueOrDefault("firmware"),
        IpAddress: f.GetValueOrDefault("ip"));

    // An unreadable lamp stays null rather than defaulting to off: calling a running machine stopped is the worse error.
    private static bool? Lamp(Dictionary<string, string> f, string? slot) =>
        slot is null || !f.TryGetValue(slot, out var v) ? null
        : v.Equals("ON", StringComparison.OrdinalIgnoreCase) ? true
        : v.Equals("OFF", StringComparison.OrdinalIgnoreCase) ? false
        : null;

    // "lamp1" reads "blink1".
    private static bool? Blink(Dictionary<string, string> f, string? slot)
    {
        if (slot is null) return null;
        var suffix = slot.StartsWith("lamp", StringComparison.OrdinalIgnoreCase) ? slot[4..] : slot;
        return !f.TryGetValue("blink" + suffix, out var v) ? null
            : v.Equals("YES", StringComparison.OrdinalIgnoreCase) ? true
            : v.Equals("NO", StringComparison.OrdinalIgnoreCase) ? false
            : null;
    }

    /// <summary>Lamp payloads are LAMP_ON or LAMP_OFF, case-insensitive. Anything else is rejected.</summary>
    public static bool? ReadLampPayload(string payload) =>
        payload.Equals("LAMP_ON", StringComparison.OrdinalIgnoreCase) ? true
        : payload.Equals("LAMP_OFF", StringComparison.OrdinalIgnoreCase) ? false
        : null;
}
