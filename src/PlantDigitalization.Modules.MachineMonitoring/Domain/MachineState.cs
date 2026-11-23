namespace PlantDigitalization.Modules.MachineMonitoring.Domain;

/// <summary>One lamp's last known signal.</summary>
public sealed class LampState
{
    /// <summary>The last real signal received. Never cleared just because the controller went quiet.</summary>
    public bool IsOn { get; set; }
    public bool IsBlinking { get; set; }
    /// <summary>As of the last tick, whether this lamp is believed unreachable. Does not touch IsOn.</summary>
    public bool IsOfflineCached { get; set; }
    /// <summary>Last time the value actually changed. Used for blink detection.</summary>
    public DateTime? LastToggleUtc { get; set; }
    /// <summary>Last time any message mentioned this lamp. Used for offline detection.</summary>
    public DateTime? LastMessageUtc { get; set; }
    public int RecentToggleCount { get; set; }

    public bool IsStale(TimeSpan threshold, DateTime nowUtc) =>
        LastMessageUtc is null || nowUtc - LastMessageUtc.Value > threshold;

    public LampState Clone() => (LampState)MemberwiseClone();
}

/// <summary>The live snapshot of one machine, persisted after every message so a restart resumes where it left off.</summary>
public sealed class MachineState
{
    public Guid MachineId { get; set; }
    // One per signal channel (see SignalChannels): Red is the stop signal, Yellow the warning,
    // Green running, whatever colour the lamps are. A channel the machine has no lamp for stays off.
    public LampState Red { get; set; } = new();
    public LampState Yellow { get; set; } = new();
    public LampState Green { get; set; } = new();

    public DateTime? LastHeartbeatUtc { get; set; }
    public long? UptimeSeconds { get; set; }
    public int? WifiRssi { get; set; }
    public string? Firmware { get; set; }
    public string? IpAddress { get; set; }

    public bool IsOffline { get; set; } = true;
    public string Status { get; set; } = MachineStatuses.Offline;
    /// <summary>When the current status began. Drives the timer on each board tile.</summary>
    public DateTime? StatusSinceUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }

    /// <summary>The latest moment anything was heard from the controller.</summary>
    public DateTime? LastSeenUtc
    {
        get
        {
            DateTime? max = LastHeartbeatUtc;
            foreach (var t in new[] { Red.LastMessageUtc, Yellow.LastMessageUtc, Green.LastMessageUtc })
                if (t is not null && (max is null || t > max)) max = t;
            return max;
        }
    }

    public LampState Lamp(string color) => color switch
    {
        SignalChannels.Stop => Red,
        SignalChannels.Run => Green,
        _ => Yellow,
    };

    public MachineState Clone()
    {
        var copy = (MachineState)MemberwiseClone();
        copy.Red = Red.Clone();
        copy.Yellow = Yellow.Clone();
        copy.Green = Green.Clone();
        return copy;
    }
}
