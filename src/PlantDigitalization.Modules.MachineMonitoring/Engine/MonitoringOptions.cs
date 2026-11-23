namespace PlantDigitalization.Modules.MachineMonitoring.Engine;

/// <summary>Timing rules for machine status. Values carried over unchanged from the original Machine Monitor.</summary>
public sealed class MonitoringOptions
{
    public const string SectionName = "Monitoring";

    /// <summary>How often controllers send a heartbeat.</summary>
    public int HeartbeatIntervalSeconds { get; set; } = 60;
    /// <summary>No message for longer than this and the machine is offline (three missed beats).</summary>
    public int OfflineThresholdSeconds { get; set; } = 180;
    public int HeartbeatRetentionDays { get; set; } = 90;
    /// <summary>Toggles closer together than this count towards a blink.</summary>
    public int BlinkGapThresholdSeconds { get; set; } = 3;
    public int MinTogglesForBlink { get; set; } = 2;
    /// <summary>How often blink settling and offline detection run.</summary>
    public int TickSeconds { get; set; } = 5;

    public TimeSpan OfflineThreshold => TimeSpan.FromSeconds(OfflineThresholdSeconds);
    public TimeSpan HeartbeatInterval => TimeSpan.FromSeconds(HeartbeatIntervalSeconds);
    public TimeSpan BlinkGap => TimeSpan.FromSeconds(BlinkGapThresholdSeconds);
}

/// <summary>MQTT broker connection. The password never lives in appsettings.json.</summary>
public sealed class MqttOptions
{
    public const string SectionName = "Mqtt";

    public string Host { get; set; } = "";
    /// <summary>1883 for plain MQTT (existing controllers), 8883 for MQTT over TLS (recommended).</summary>
    public int Port { get; set; } = 1883;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public bool UseTls { get; set; }
    /// <summary>Development only: accept a self-signed broker certificate.</summary>
    public bool AllowUntrustedCertificate { get; set; }
    public string ClientIdPrefix { get; set; } = "PlantDigitalization";
    public int ReconnectDelaySeconds { get; set; } = 5;
}

/// <summary>Where machine ingestion runs.</summary>
public sealed class IngestionOptions
{
    public const string SectionName = "Ingestion";

    /// <summary>
    /// False in production: ingestion runs as its own Windows service. True for a
    /// single-process development or small-site setup.
    /// </summary>
    public bool RunInApi { get; set; }
}
