namespace PlantDigitalization.Modules.Production.Domain;

/// <summary>
/// What the Production module knows about a monitored machine beyond its lamps: how it is
/// connected, which SAP work centre it is, and the cycle time used when no order says otherwise.
/// </summary>
public sealed class MachineProfile
{
    public Guid MachineId { get; set; }
    /// <summary><see cref="MachineKinds"/>.</summary>
    public string Kind { get; set; } = MachineKinds.Conventional;
    /// <summary>The machining process, for example "Gear hobbing".</summary>
    public string Process { get; set; } = "";
    /// <summary>Make and controller, for example "Liebherr LC 180 · Siemens 840D sl".</summary>
    public string? Model { get; set; }
    /// <summary>Where status and part counts come from, for example "OPC UA via edge gateway".</summary>
    public string? SignalSource { get; set; }
    /// <summary>The SAP work centre this machine is. Production orders are routed to it by this key.</summary>
    public string? WorkCenter { get; set; }
    /// <summary>Fallback standard cycle time when the running order carries none.</summary>
    public double StandardCycleSeconds { get; set; } = 60;
}

public static class MachineKinds
{
    public const string Cnc = "cnc";
    public const string Conventional = "conventional";
    public static readonly IReadOnlyList<string> All = [Cnc, Conventional];
}

/// <summary>
/// A shift in the plant's working pattern, in plant-local minutes after midnight. A shift may run
/// past midnight. One planned break per shift is excluded from planned production time.
/// </summary>
public sealed class ShiftDefinition
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PlantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int StartMinute { get; set; }
    public int DurationMinutes { get; set; } = 480;
    /// <summary>Minutes from the shift start to the planned break.</summary>
    public int BreakOffsetMinutes { get; set; }
    public int BreakMinutes { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>Why a machine stopped. Planned reasons (preventive maintenance, no plan) are excluded from availability.</summary>
public sealed class DowntimeReason
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The name in the plant's own language (Punjabi at GNA), shown to operators who choose it; empty = the English name.</summary>
    public string? LocalName { get; set; }
    /// <summary>Grouping for the loss analysis, for example "Breakdown" or "Setup and changeover".</summary>
    public string Category { get; set; } = "";
    public bool IsPlanned { get; set; }
    public string Color { get; set; } = "#64748B";
    public int SortOrder { get; set; }
}

/// <summary>An operator's or supervisor's reason for one stop, keyed by the machine and the moment the stop began.</summary>
public sealed class DowntimeEntry
{
    public long Id { get; set; }
    public Guid MachineId { get; set; }
    public DateTime StopStartUtc { get; set; }
    public string ReasonCode { get; set; } = "";
    public string? Comment { get; set; }
    public Guid? EnteredBy { get; set; }
    public string EnteredByName { get; set; } = "";
    public DateTime EnteredUtc { get; set; }
}

/// <summary>Parts reported by a machine: one row per controller message (live) or per interval (imported history).</summary>
public sealed class ProductionCount
{
    public long Id { get; set; }
    public Guid MachineId { get; set; }
    public DateTime TimestampUtc { get; set; }
    public int Good { get; set; }
    public int Reject { get; set; }
    /// <summary>Set on the row a manual rejection writes (Good = −quantity, Reject = +quantity); removed with it.</summary>
    public long? RejectionId { get; set; }
}

public static class OrderStatuses
{
    public const string Released = "released";
    public const string Running = "running";
    public const string Completed = "completed";
}

/// <summary>A production order received from SAP S/4HANA, with what the floor did against it.</summary>
public sealed class ProductionOrder
{
    public string OrderNumber { get; set; } = "";
    public Guid PlantId { get; set; }
    public string Operation { get; set; } = "0010";
    public string Material { get; set; } = "";
    public string MaterialDescription { get; set; } = "";
    public string WorkCenter { get; set; } = "";
    /// <summary>Resolved from <see cref="WorkCenter"/> through the machine profiles.</summary>
    public Guid? MachineId { get; set; }
    public int PlannedQuantity { get; set; }
    public string Unit { get; set; } = "PC";
    /// <summary>From the SAP routing's standard values: the time one part should take on this work centre.</summary>
    public double StandardCycleSeconds { get; set; }
    public DateTime PlannedStartUtc { get; set; }
    public DateTime PlannedEndUtc { get; set; }
    public string Status { get; set; } = OrderStatuses.Released;
    public DateTime? ActualStartUtc { get; set; }
    public DateTime? ActualEndUtc { get; set; }
    /// <summary>What SAP has confirmed so far, from the confirmations posted to it.</summary>
    public int ConfirmedYield { get; set; }
    public int ConfirmedScrap { get; set; }
    public DateTime SyncedUtc { get; set; }
}

public static class ConfirmationStatuses
{
    public const string Queued = "queued";
    public const string Posted = "posted";
    public const string Failed = "failed";
}

/// <summary>A shift's output on one order, to be posted to SAP as a production order confirmation.</summary>
public sealed class SapConfirmation
{
    public long Id { get; set; }
    public string OrderNumber { get; set; } = "";
    public string Operation { get; set; } = "0010";
    public Guid MachineId { get; set; }
    public string WorkCenter { get; set; } = "";
    public DateTime FromUtc { get; set; }
    public DateTime ToUtc { get; set; }
    public int Yield { get; set; }
    public int Scrap { get; set; }
    public double RunMinutes { get; set; }
    public double DowntimeMinutes { get; set; }
    public bool FinalConfirmation { get; set; }
    public string Status { get; set; } = ConfirmationStatuses.Queued;
    /// <summary>The confirmation group and counter SAP returned, for example "1004211/3".</summary>
    public string? SapReference { get; set; }
    public string? Message { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? PostedUtc { get; set; }
}

/// <summary>One exchange with SAP, kept as the integration log.</summary>
public sealed class IntegrationRun
{
    public long Id { get; set; }
    /// <summary>orders-pull or confirmations-post.</summary>
    public string Kind { get; set; } = "";
    /// <summary>scheduled or the user who started it.</summary>
    public string Trigger { get; set; } = "";
    public DateTime StartedUtc { get; set; }
    public DateTime? FinishedUtc { get; set; }
    /// <summary>ok, partial or failed.</summary>
    public string Status { get; set; } = "";
    public int Items { get; set; }
    public string? Message { get; set; }
}
