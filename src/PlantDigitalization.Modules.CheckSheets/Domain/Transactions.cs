using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.CheckSheets.Domain;

// =====================================================================================================
//  TRANSACTIONS. One submission per filled form (any of the five form kinds), with its answers,
//  readings, photos, kind-specific details and an approval history. Monthly sign-offs are separate.
//  Names (checked by, engineer …) are stored as written, so a sheet reads the same years later.
// =====================================================================================================

public static class ApprovalStatuses
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    /// <summary>Sent back to the operator with a remark; they correct and resubmit.</summary>
    public const string Rejected = "rejected";
}

public sealed class Submission : IPlantOwned, IOwnedByUser
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Human record number from a database sequence, shown as CS-000123.</summary>
    public long RecordNo { get; set; }
    public Guid PlantId { get; set; }
    public Guid? DepartmentId { get; set; }
    public Guid TemplateId { get; set; }
    /// <summary>The exact version the sheet was filled on.</summary>
    public Guid TemplateVersionId { get; set; }
    public string FormKind { get; set; } = FormKinds.Grid;
    public DateOnly EntryDate { get; set; }
    public string? ShiftCode { get; set; }
    public string? ItemCode { get; set; }
    public Guid? MachineId { get; set; }
    public string? MachineText { get; set; }
    public string? MachineNo { get; set; }
    public string? CheckedBy { get; set; }
    public string? EngineerName { get; set; }
    public string? E1Sign { get; set; }
    public string? LineIncharge { get; set; }
    /// <summary>Production this shift, in 1000 pcs.</summary>
    public decimal? Production { get; set; }
    public string? Remarks { get; set; }
    public DateTime FilledAtUtc { get; set; }

    /// <summary>The portal user who submitted it (the "own" scope).</summary>
    public Guid CreatedBy { get; set; }
    public string SubmittedByName { get; set; } = "";
    public Guid? ApproverUserId { get; set; }
    public string? ApproverName { get; set; }
    public string Status { get; set; } = ApprovalStatuses.Pending;
    public Guid? DecidedBy { get; set; }
    public string? DecidedByName { get; set; }
    public DateTime? DecidedUtc { get; set; }
    public string? DecisionRemark { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public uint Version { get; set; }

    public List<SubmissionResponse> Responses { get; set; } = new();
    public List<SubmissionReading> Readings { get; set; } = new();
    public List<SubmissionPhoto> Photos { get; set; } = new();
    public List<SubmissionHistory> History { get; set; } = new();
    public List<WasteQuantity> WasteQuantities { get; set; } = new();
    public List<SubmissionFieldValue> FieldValues { get; set; } = new();
    public SliderDetail? Slider { get; set; }
    public BreakdownDetail? Breakdown { get; set; }
}

public static class CheckResults
{
    public const string Ok = "ok";
    public const string NotOk = "nok";
    /// <summary>Repaired (legacy ⊗; still read, no longer offered).</summary>
    public const string Repaired = "rep";
    /// <summary>Not checked this time (optional sections).</summary>
    public const string NotChecked = "na";
}

/// <summary>One check point answer. On the slider record each point has two answers: Role "op" and "li".</summary>
public sealed class SubmissionResponse
{
    public long Id { get; set; }
    public Guid SubmissionId { get; set; }
    public Guid? PointId { get; set; }
    public string SectionKey { get; set; } = "";
    public string SectionTitle { get; set; } = "";
    public string PointName { get; set; } = "";
    public string Frequency { get; set; } = Frequencies.Daily;
    public string InputType { get; set; } = PointTypes.Check;
    public string Role { get; set; } = "";
    public string Result { get; set; } = CheckResults.Ok;
    public string? Value { get; set; }
    public string? Remark { get; set; }
    /// <summary>Mandatory for every ✗ / NG.</summary>
    public string? Reason { get; set; }
    public string? ReasonDetail { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>The answer to one extra field of the form; label and key are kept as they were when filled.</summary>
public sealed class SubmissionFieldValue
{
    public Guid SubmissionId { get; set; }
    public Guid FieldId { get; set; }
    public string FieldKey { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>As entered (numbers, dates and times in invariant form).</summary>
    public string Value { get; set; } = "";
    /// <summary>Set for number fields, for reports.</summary>
    public decimal? NumberValue { get; set; }
}

public static class ReadingStatuses
{
    public const string Ok = "ok";
    public const string Above = "above";
    public const string Below = "below";
}

/// <summary>One measured sample. Out-of-standard samples carry the actual value, a reason and remarks.</summary>
public sealed class SubmissionReading
{
    public long Id { get; set; }
    public Guid SubmissionId { get; set; }
    public int SampleNo { get; set; }
    public decimal Value { get; set; }
    public string Status { get; set; } = ReadingStatuses.Ok;
    public string? Reason { get; set; }
    public string? Remark { get; set; }
}

public sealed class SubmissionPhoto
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid SubmissionId { get; set; }
    /// <summary>The file in the portal's secure file store.</summary>
    public Guid StoredFileId { get; set; }
    public string FileName { get; set; } = "";
    public DateTime CapturedUtc { get; set; }
}

public static class HistoryActions
{
    public const string Submitted = "submitted";
    public const string Resubmitted = "resubmitted";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
}

public sealed class SubmissionHistory
{
    public long Id { get; set; }
    public Guid SubmissionId { get; set; }
    public string Action { get; set; } = "";
    public Guid ByUserId { get; set; }
    public string ByName { get; set; } = "";
    public DateTime AtUtc { get; set; }
    public string? Remark { get; set; }
}

/// <summary>Slider Changing Record (IVAF 26/04): time, from → to, and who checked.</summary>
public sealed class SliderDetail
{
    public Guid SubmissionId { get; set; }
    public TimeOnly ChangeTime { get; set; }
    public string SliderFrom { get; set; } = "";
    public string SliderTo { get; set; } = "";
    public string OperatorName { get; set; } = "";
    public string LineInchargeName { get; set; } = "";
    public string? SignName { get; set; }
}

public static class BreakdownTypes
{
    public const string Minor = "Minor";
    public const string Medium = "Medium";
    public const string Major = "Major";

    /// <summary>Minor below 15 min, Medium 15–45, Major above 45.</summary>
    public static string Of(int minutes) => minutes > 45 ? Major : minutes >= 15 ? Medium : Minor;
}

/// <summary>Machine Breakdown Sheet (IVAF 32/01). Each entry also rolls up into the Breakdown / PM record.</summary>
public sealed class BreakdownDetail
{
    public Guid SubmissionId { get; set; }
    public TimeOnly? StopTime { get; set; }
    public string Description { get; set; } = "";
    public int MinutesLost { get; set; }
    public string BreakdownType { get; set; } = BreakdownTypes.Minor;
    public string? SpareParts { get; set; }
    public string? CorrectiveAction { get; set; }
    public string? LogRemarks { get; set; }
    public string? DoneBy { get; set; }
    public string? VerifiedBy { get; set; }
    /// <summary>LOTO, Not Required, No.</summary>
    public string? Loto { get; set; }
    /// <summary>Checked OK, Not OK — follow up, Pending.</summary>
    public string? QualityAfterRepair { get; set; }
    public List<BreakdownProblem> Problems { get; set; } = new();
}

public sealed class BreakdownProblem
{
    public Guid SubmissionId { get; set; }
    public string CategoryCode { get; set; } = "";
}

/// <summary>Daily Waste Record (IVAF 25/01): quantity per waste category for one shift and item.</summary>
public sealed class WasteQuantity
{
    public Guid SubmissionId { get; set; }
    public Guid WasteCategoryId { get; set; }
    public decimal Quantity { get; set; }
}

/// <summary>Monthly sign-off on a sheet (per machine where the sheet is per machine; per item on the waste record).</summary>
public sealed class MonthlySignoff : IPlantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PlantId { get; set; }
    public Guid TemplateId { get; set; }
    public DateOnly Month { get; set; }
    /// <summary>Machine (or item for the waste record); empty for the whole sheet.</summary>
    public string Subject { get; set; } = "";
    public string RoleLabel { get; set; } = "";
    public string SignerName { get; set; } = "";
    public DateOnly SignDate { get; set; }
    public Guid SignedByUserId { get; set; }
    public DateTime UpdatedUtc { get; set; }
}
