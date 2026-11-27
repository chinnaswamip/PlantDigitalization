namespace PlantDigitalization.Modules.Production.Domain;

/// <summary>
/// A check sheet the plant uses on its machines: a start-of-shift machine check, a patrol inspection.
/// It applies to the machines whose process is listed (all machines when the list is empty) and falls
/// due once per shift or at a fixed interval through the shift.
/// </summary>
public sealed class CheckSheetTemplate
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PlantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The name in the plant's own language (Punjabi at GNA), shown to operators who choose it; empty = the English name.</summary>
    public string? LocalName { get; set; }
    public string? Description { get; set; }
    /// <summary><see cref="CheckFrequencies"/>.</summary>
    public string Frequency { get; set; } = CheckFrequencies.Shift;
    /// <summary>For <see cref="CheckFrequencies.Interval"/>: minutes between checks, the first one this long after the shift starts.</summary>
    public int IntervalMinutes { get; set; }
    /// <summary>Minutes after a check opens before it counts as late.</summary>
    public int GraceMinutes { get; set; } = 30;
    /// <summary>Machine processes it applies to, for example "Gear hobbing". Empty = every machine.</summary>
    public List<string> Processes { get; set; } = [];
    public bool Active { get; set; } = true;
    public int SortOrder { get; set; }
    public List<CheckItem> Items { get; set; } = [];
}

public static class CheckFrequencies
{
    public const string Shift = "shift";
    public const string Interval = "interval";
}

/// <summary>One line of a check sheet: a yes/no check, or a measurement with its limits.</summary>
public sealed class CheckItem
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TemplateId { get; set; }
    public int SortOrder { get; set; }
    public string Text { get; set; } = "";
    /// <summary>The line in the plant's own language (Punjabi at GNA); empty = the English text.</summary>
    public string? LocalText { get; set; }
    /// <summary><see cref="CheckItemKinds"/>.</summary>
    public string Kind { get; set; } = CheckItemKinds.OkNotOk;
    /// <summary>How it is checked, for example "Visual" or "Span micrometer".</summary>
    public string? Method { get; set; }
    public string? Unit { get; set; }
    public double? Nominal { get; set; }
    public double? Lower { get; set; }
    public double? Upper { get; set; }

    public bool InLimits(double v) => (Lower is null || v >= Lower) && (Upper is null || v <= Upper);
}

public static class CheckItemKinds
{
    public const string OkNotOk = "ok";
    public const string Number = "number";
}

/// <summary>
/// A filled-in check sheet for one machine and one due slot (the shift, or one interval check in it).
/// One entry per template, machine and slot.
/// </summary>
public sealed class CheckEntry
{
    public long Id { get; set; }
    public Guid PlantId { get; set; }
    public Guid TemplateId { get; set; }
    public Guid MachineId { get; set; }
    /// <summary>The slot this entry fills, for example "20261124-A" or "20261124-A-2".</summary>
    public string SlotKey { get; set; } = "";
    public DateOnly ShiftDate { get; set; }
    public string ShiftCode { get; set; } = "";
    public DateTime OpensUtc { get; set; }
    public DateTime DueUtc { get; set; }
    public DateTime SubmittedUtc { get; set; }
    public Guid? SubmittedBy { get; set; }
    public string SubmittedByName { get; set; } = "";
    /// <summary>Number of items outside limits or marked not OK; 0 = the sheet passed.</summary>
    public int FailedItems { get; set; }
    public string? OrderNumber { get; set; }
    public string? Remarks { get; set; }
    public List<CheckResult> Results { get; set; } = [];
}

public sealed class CheckResult
{
    public long Id { get; set; }
    public long EntryId { get; set; }
    public Guid ItemId { get; set; }
    public bool Ok { get; set; }
    public double? Value { get; set; }
}
