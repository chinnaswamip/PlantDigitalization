namespace PlantDigitalization.Modules.Production.Domain;

/// <summary>
/// The cycle time of one component (material) on one machine. It sets the target and the performance
/// standard whenever that component runs there, ahead of the order's routing time and the machine default.
/// </summary>
public sealed class MachineComponent
{
    public Guid MachineId { get; set; }
    public string Material { get; set; } = "";
    public string Description { get; set; } = "";
    public double CycleSeconds { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public string UpdatedBy { get; set; } = "";
}

/// <summary>Why parts were rejected, from the plant's own list.</summary>
public sealed class RejectReason
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The name in the plant's own language (Punjabi at GNA), shown to operators who choose it; empty = the English name.</summary>
    public string? LocalName { get; set; }
    public string Category { get; set; } = "";
    public int SortOrder { get; set; }
}

public static class Dispositions
{
    public const string Scrap = "scrap";
    public const string Rework = "rework";
}

/// <summary>
/// Parts an operator declared rejected against a job (production order) on a machine in a shift. Each entry
/// also writes a count row moving the quantity from good to rejected, so OEE, order progress and the SAP
/// scrap confirmation all include it.
/// </summary>
public sealed class RejectionEntry
{
    public long Id { get; set; }
    public Guid PlantId { get; set; }
    public Guid MachineId { get; set; }
    public string? OrderNumber { get; set; }
    public string? Material { get; set; }
    public DateOnly ShiftDate { get; set; }
    public string ShiftCode { get; set; } = "";
    /// <summary>When the rejection counts in the figures: the entry time, held inside the shift it was entered for.</summary>
    public DateTime AttributedUtc { get; set; }
    public int Quantity { get; set; }
    public string ReasonCode { get; set; } = "";
    /// <summary><see cref="Dispositions"/>.</summary>
    public string Disposition { get; set; } = Dispositions.Scrap;
    public string? Remarks { get; set; }
    public Guid? EnteredBy { get; set; }
    public string EnteredByName { get; set; } = "";
    public DateTime EnteredUtc { get; set; }
}

/// <summary>
/// An operator taking charge of a machine in a shift. They run it from <see cref="SignedOnUtc"/> (or the shift start
/// for the first one) until the next operator signs on or the shift ends; the operator report is built from these.
/// </summary>
public sealed class OperatorShift
{
    public long Id { get; set; }
    public Guid PlantId { get; set; }
    public Guid MachineId { get; set; }
    public DateOnly ShiftDate { get; set; }
    public string ShiftCode { get; set; } = "";
    public Guid? UserId { get; set; }
    public string OperatorName { get; set; } = "";
    public DateTime SignedOnUtc { get; set; }
}
