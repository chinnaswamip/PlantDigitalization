namespace PlantDigitalization.Modules.MachineMonitoring.Domain;

/// <summary>A genuine change of one lamp. Only real changes are written, which keeps the hour maths exact.</summary>
public sealed class MachineStatusEvent
{
    public long Id { get; set; }
    public Guid MachineId { get; set; }
    public string LightColor { get; set; } = "";
    public bool IsOn { get; set; }
    public DateTime TimestampUtc { get; set; }
}

/// <summary>A raw controller heartbeat, kept for the retention window.</summary>
public sealed class MachineHeartbeat
{
    public long Id { get; set; }
    public Guid MachineId { get; set; }
    public DateTime TimestampUtc { get; set; }
    public long? UptimeSeconds { get; set; }
    public int? WifiRssi { get; set; }
    public string? Firmware { get; set; }
    public string? IpAddress { get; set; }
    public bool? RedOn { get; set; }
    public bool? YellowOn { get; set; }
    public bool? GreenOn { get; set; }
    public bool? RedBlinking { get; set; }
    public bool? YellowBlinking { get; set; }
    public bool? GreenBlinking { get; set; }
}

/// <summary>The machine went offline or came back. Never expires: reports rely on it.</summary>
public sealed class MachineConnectivityEvent
{
    public long Id { get; set; }
    public Guid MachineId { get; set; }
    public bool IsOnline { get; set; }
    public DateTime TimestampUtc { get; set; }
    /// <summary>For an offline event, when the controller was last actually heard.</summary>
    public DateTime LastSeenUtc { get; set; }
}

/// <summary>Gives an operator sight of one machine. Roles that see the whole plant do not need these.</summary>
public sealed class UserMachineAssignment
{
    public Guid UserId { get; set; }
    public Guid MachineId { get; set; }
}
