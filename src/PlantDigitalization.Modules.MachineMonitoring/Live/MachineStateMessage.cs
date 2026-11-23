using PlantDigitalization.Modules.MachineMonitoring.Domain;

namespace PlantDigitalization.Modules.MachineMonitoring.Live;

/// <summary>
/// The live state of one machine as sent to screens and between processes.
/// Small enough for a PostgreSQL NOTIFY payload (limit 8000 bytes).
/// </summary>
public sealed record MachineStateMessage(
    Guid MachineId,
    string Status,
    DateTime? StatusSinceUtc,
    bool RedOn, bool YellowOn, bool GreenOn,
    bool RedBlinking, bool YellowBlinking, bool GreenBlinking,
    bool IsOffline,
    DateTime? LastSeenUtc,
    DateTime? LastHeartbeatUtc,
    long? UptimeSeconds,
    int? WifiRssi,
    string? Firmware,
    string? IpAddress)
{
    public static MachineStateMessage From(MachineState s) => new(
        s.MachineId, s.Status, s.StatusSinceUtc,
        s.Red.IsOn, s.Yellow.IsOn, s.Green.IsOn,
        s.Red.IsBlinking, s.Yellow.IsBlinking, s.Green.IsBlinking,
        s.IsOffline, s.LastSeenUtc, s.LastHeartbeatUtc,
        s.UptimeSeconds, s.WifiRssi, s.Firmware, s.IpAddress);

    public static MachineStateMessage NeverSeen(Guid machineId) => new(
        machineId, MachineStatuses.Offline, null, false, false, false, false, false, false,
        true, null, null, null, null, null, null);
}

public static class NotificationChannels
{
    /// <summary>Payload: a MachineStateMessage as JSON.</summary>
    public const string MachineState = "pd_machine_state";
    /// <summary>Payload: "machines" when machines or topics changed; "layouts:{plantId}" when a board changed.</summary>
    public const string MonitoringConfig = "pd_monitoring_config";

    public const string MachinesChanged = "machines";
    public static string LayoutsChanged(Guid plantId) => $"layouts:{plantId:N}";
}
