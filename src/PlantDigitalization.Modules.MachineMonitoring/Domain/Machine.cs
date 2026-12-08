namespace PlantDigitalization.Modules.MachineMonitoring.Domain;

/// <summary>
/// A machine fitted with a Tracium IoT controller. Its tower lamps are set up per
/// machine: how many there are, what colour each is and what each one means.
/// </summary>
public sealed class Machine : PlantDigitalization.Platform.Contracts.IPlantOwned, PlantDigitalization.Platform.Contracts.ILineOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PlantId { get; set; }
    public Guid? LineId { get; set; }

    /// <summary>Plant-unique number, carried over from the original Machine Monitor.</summary>
    public int MachineNumber { get; set; }
    public string DisplayName { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>The tower, top lamp first. Between <see cref="MachineLamp.MinPerMachine"/> and <see cref="MachineLamp.MaxPerMachine"/>.</summary>
    public List<MachineLamp> Lamps { get; set; } = new();
    /// <summary>Optional. When empty, or when it names another controller, "{prefix}/heartbeat" is used.</summary>
    public string? HeartbeatTopic { get; set; }

    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>
/// One lamp on a machine's tower. Colour is only what the board draws; the signal
/// is what the lamp means and is the only thing status and reports look at, so an
/// amber lamp can mean "running" on one machine and "warning" on another.
/// </summary>
public sealed class MachineLamp
{
    public const int MinPerMachine = 2;
    public const int MaxPerMachine = 3;

    public Guid MachineId { get; set; }
    /// <summary>1 is the top of the tower.</summary>
    public int Position { get; set; }
    public string Color { get; set; } = LampColors.Red;
    public string Signal { get; set; } = LampSignals.Stopped;
    /// <summary>The exact MQTT topic the controller publishes this lamp on. Matched case-sensitively, as MQTT does.</summary>
    public string Topic { get; set; } = "";
}

/// <summary>The colours a lamp can be drawn in.</summary>
public static class LampColors
{
    public const string Red = "red";
    public const string Amber = "amber";
    public const string Yellow = "yellow";
    public const string Green = "green";
    public const string Blue = "blue";
    public const string White = "white";

    public static readonly IReadOnlyList<string> All = [Red, Amber, Yellow, Green, Blue, White];
}

/// <summary>
/// What a lit lamp tells the floor. Each signal can be given by at most one lamp per
/// machine, and every machine needs a running and a stopped lamp.
/// </summary>
public static class LampSignals
{
    public const string Running = "running";
    public const string Warning = "warning";
    public const string Stopped = "stopped";

    public static readonly IReadOnlyList<string> All = [Running, Warning, Stopped];

    /// <summary>The channel the engine and the history track this signal under.</summary>
    public static string Channel(string signal) => signal switch
    {
        Stopped => SignalChannels.Stop,
        Warning => SignalChannels.Warning,
        _ => SignalChannels.Run,
    };
}

/// <summary>
/// The engine and the history keep one channel per signal, under the keys the original
/// Machine Monitor used. They name the signal, not the colour of any lamp: an amber
/// lamp that means "running" is tracked on <see cref="Run"/>.
/// </summary>
public static class SignalChannels
{
    public const string Stop = "red";
    public const string Warning = "yellow";
    public const string Run = "green";

    public static readonly IReadOnlyList<string> All = [Stop, Warning, Run];
}

/// <summary>The status shown on the board and in reports. The most urgent lit signal wins.</summary>
public static class MachineStatuses
{
    public const string Running = "running";   // running signal
    public const string Warning = "warning";   // warning signal (still producing)
    public const string Stopped = "stopped";   // stop signal
    public const string Idle = "idle";         // reporting, no signal lit
    public const string Offline = "offline";   // controller not heard for longer than the threshold
}
