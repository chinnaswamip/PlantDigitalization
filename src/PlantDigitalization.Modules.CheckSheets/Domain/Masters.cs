using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.CheckSheets.Domain;

// =====================================================================================================
//  MASTER DATA. Global masters (categories, templates and their structure, reasons, waste and breakdown
//  categories) describe the controlled documents. Plant masters (departments, shifts, machines, items,
//  mappings, user profiles) belong to one plant.
// =====================================================================================================

/// <summary>QUALITY, ATTRIBUTE, INSPECTION, BREAKDOWN, WASTE: the menu groups of check sheets.</summary>
public sealed class Category
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";
    public int SortOrder { get; set; }
}

public static class FormKinds
{
    /// <summary>Monthly grid: day columns, check points by section, optional measurement scale and production.</summary>
    public const string Grid = "grid";
    /// <summary>5S daily inspection: three shift columns per day, areas OK/NG, evaluation, line incharge.</summary>
    public const string FiveS = "five_s";
    /// <summary>Slider changing record: one row per change, every point confirmed by operator and line incharge.</summary>
    public const string Slider = "slider";
    /// <summary>Machine breakdown sheet: one row per breakdown, minutes lost, problem categories.</summary>
    public const string Breakdown = "breakdown";
    /// <summary>Daily waste record: quantities per waste category per shift.</summary>
    public const string Waste = "waste";
}

public static class SymbolModes
{
    /// <summary>A √, B ○, C △ (monthly sheet shows ✓/✗ only since V12).</summary>
    public const string Shift = "shift";
    public const string Ok = "ok";
    /// <summary>OK / NG buttons instead of ✓ / ✗.</summary>
    public const string OkNg = "okng";
}

/// <summary>
/// A check sheet as the plant knows it ("5VS — Top Stop Thickness"): its stable identity, menu group and form kind.
/// Departments and users are mapped to the form; what is printed and checked lives in its versions.
/// </summary>
public sealed class Template
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Stable key used in links and by custom print layouts: "ivaf05", "slider", "waste" …</summary>
    public string Key { get; set; } = "";
    public string CategoryCode { get; set; } = "";
    public string FormKind { get; set; } = FormKinds.Grid;
    public int SortOrder { get; set; }
    /// <summary>False: withdrawn; no longer offered for entry, history stays readable.</summary>
    public bool IsActive { get; set; } = true;
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public List<TemplateVersion> Versions { get; set; } = new();
}

public static class VersionStatuses
{
    /// <summary>Being prepared by an admin; not visible to users.</summary>
    public const string Draft = "draft";
    /// <summary>The version used for new entries. At most one per form.</summary>
    public const string Published = "published";
    /// <summary>Replaced by a newer version; records filled on it still show it.</summary>
    public const string Retired = "retired";
}

public static class PrintLayouts
{
    /// <summary>The layout generated from the version's definition (any form).</summary>
    public const string Standard = "standard";
    /// <summary>Prefix of a reproduction of the original paper form: "paper:ivaf05".</summary>
    public const string PaperPrefix = "paper:";
}

/// <summary>
/// One revision of a controlled document (IVAF 05/04 w.e.f 01/08/2023): everything that is printed and checked.
/// A published version is never edited; changes are made in a new draft, which replaces it when published.
/// </summary>
public sealed class TemplateVersion
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TemplateId { get; set; }
    public Template? Template { get; set; }
    public int VersionNo { get; set; } = 1;
    public string Status { get; set; } = VersionStatuses.Draft;
    public string DocCode { get; set; } = "";
    public DateOnly Wef { get; set; }
    public string Title { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Department as printed on the form ("VISLON ASSEMBLY").</summary>
    public string PrintedDepartment { get; set; } = "";
    public string? DefaultItem { get; set; }
    public string? DefaultMachine { get; set; }
    public bool ShiftBased { get; set; } = true;
    public string SymbolMode { get; set; } = SymbolModes.Shift;
    public bool RequiresCheckedBy { get; set; } = true;
    public string? CheckedByLabel { get; set; }
    public bool HasProduction { get; set; } = true;
    public bool HasE1Sign { get; set; } = true;
    public bool HasLineIncharge { get; set; }
    public bool MachineNoSeparate { get; set; }
    public bool HideItem { get; set; }
    public bool ItemRow { get; set; }
    /// <summary><see cref="PrintLayouts.Standard"/> or "paper:&lt;key&gt;".</summary>
    public string PrintLayout { get; set; } = PrintLayouts.Standard;
    /// <summary>What changed in this version (shown in the version history).</summary>
    public string? ChangeNote { get; set; }
    public DateTime CreatedUtc { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime? PublishedUtc { get; set; }
    public Guid? PublishedBy { get; set; }
    public DateTime? RetiredUtc { get; set; }

    public TemplateSpec? Spec { get; set; }
    public List<TemplateSection> Sections { get; set; } = new();
    public List<TemplateField> Fields { get; set; } = new();
    public List<TemplateNote> Notes { get; set; } = new();
    public List<TemplateSignoffRole> SignoffRoles { get; set; } = new();
}

public static class FieldTypes
{
    public const string Text = "text";
    public const string Number = "number";
    public const string Date = "date";
    public const string Time = "time";
    /// <summary>One of <see cref="TemplateField.Options"/>.</summary>
    public const string Select = "select";
    /// <summary>A name, offered from the plant's people.</summary>
    public const string Person = "person";
    /// <summary>A machine from the plant's machine master.</summary>
    public const string Machine = "machine";
    /// <summary>An item from the plant's item master.</summary>
    public const string Item = "item";

    public static readonly IReadOnlySet<string> All = new HashSet<string> { Text, Number, Date, Time, Select, Person, Machine, Item };
}

/// <summary>
/// An extra header or footer field of a form (beyond the standard Date / Shift / Item / M/C / names), so a new form
/// can ask for anything ("Lot No.", "Die No.", "Ambient temperature") without a code change.
/// </summary>
public sealed class TemplateField
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TemplateVersionId { get; set; }
    /// <summary>Stable within the form across versions ("lot_no"), so reports can follow a field over versions.</summary>
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string FieldType { get; set; } = FieldTypes.Text;
    public bool IsRequired { get; set; }
    /// <summary>Choices for <see cref="FieldTypes.Select"/>.</summary>
    public List<string> Options { get; set; } = new();
    public string? Unit { get; set; }
    public decimal? MinValue { get; set; }
    public decimal? MaxValue { get; set; }
    /// <summary>"header" (before the check points) or "footer" (after them).</summary>
    public string Placement { get; set; } = "header";
    public int SortOrder { get; set; }
}

/// <summary>The measured characteristic of a quality sheet: nominal, tolerances and the printed scale.</summary>
public sealed class TemplateSpec
{
    public Guid TemplateVersionId { get; set; }
    public string Label { get; set; } = "";
    public decimal Nominal { get; set; }
    public decimal PlusTolerance { get; set; }
    public decimal MinusTolerance { get; set; }
    public decimal ScaleMin { get; set; }
    public decimal ScaleMax { get; set; }
    public decimal Step { get; set; } = 0.01m;
    public string Unit { get; set; } = "mm";

    public decimal Min => Nominal - MinusTolerance;
    public decimal Max => Nominal + PlusTolerance;
}

public sealed class TemplateSection
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TemplateVersionId { get; set; }
    /// <summary>"op" operators, "engg" engineers, "e1" E1 &amp; above, "area" 5S areas, "points" slider points.</summary>
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string RoleLabel { get; set; } = "";
    /// <summary>Optional sections offer "— not checked this time".</summary>
    public bool IsOptional { get; set; }
    public int SortOrder { get; set; }
    public List<TemplatePoint> Points { get; set; } = new();
}

public static class Frequencies
{
    public const string Daily = "daily";
    public const string Weekly = "weekly";
    public const string Monthly = "monthly";
}

public static class PointTypes
{
    public const string Check = "check";
    public const string Number = "number";
}

public sealed class TemplatePoint
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid SectionId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Second language as printed (Hindi on the slider record).</summary>
    public string? LocalName { get; set; }
    public string Frequency { get; set; } = Frequencies.Daily;
    public string InputType { get; set; } = PointTypes.Check;
    public string? Unit { get; set; }
    public decimal? MinValue { get; set; }
    public decimal? MaxValue { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class TemplateNote
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TemplateVersionId { get; set; }
    public int SortOrder { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>Monthly sign-off boxes printed on the sheet (DEPT. MGR., QUALITY INCHARGE …).</summary>
public sealed class TemplateSignoffRole
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TemplateVersionId { get; set; }
    public int SortOrder { get; set; }
    public string RoleLabel { get; set; } = "";
}

public static class ReasonKinds
{
    /// <summary>Reason for a ✗ / NG on a check point.</summary>
    public const string NotOk = "nok";
    /// <summary>Reason for a measured value outside the standard.</summary>
    public const string OutOfStandard = "oos";
}

public sealed class Reason
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Kind { get; set; } = ReasonKinds.NotOk;
    public string Text { get; set; } = "";
    /// <summary>"Other (write details)": the details box becomes mandatory.</summary>
    public bool RequiresDetail { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>The ten columns of the Daily Waste Record, with who is responsible for entering them.</summary>
public sealed class WasteCategory
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public int Number { get; set; }
    public string Name { get; set; } = "";
    public string? SubLabel { get; set; }
    /// <summary>Operator, Engineer or Manager.</summary>
    public string Responsibility { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

/// <summary>S Sensor, P Pneumatic, H Hydraulic, E Electrical, M Mechanical, O Others.</summary>
public sealed class BreakdownCategory
{
    public string Code { get; set; } = "";
    public string Label { get; set; } = "";
    public int SortOrder { get; set; }
}

// ------------------------------------------------------------------------------------- plant masters

public sealed class Department : IPlantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PlantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Head of department: the default approver.</summary>
    public Guid? HeadUserId { get; set; }
    /// <summary>Default engineer (E1 &amp; above) auto-filled on the department's sheets.</summary>
    public string? EngineerName { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public List<DepartmentTemplate> Templates { get; set; } = new();
}

public sealed class DepartmentTemplate
{
    public Guid DepartmentId { get; set; }
    public Guid TemplateId { get; set; }
}

public sealed class Shift : IPlantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PlantId { get; set; }
    /// <summary>A, B, C.</summary>
    public string Code { get; set; } = "";
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    /// <summary>√ ○ △ as printed on the sheets.</summary>
    public string Symbol { get; set; } = "";
    public int SortOrder { get; set; }
}

/// <summary>A machine as the check sheets name it: M/C type, M/C Sr. No. and type (CLOSE DEVELOP / OPEN DEVELOP / MODULE).</summary>
public sealed class Machine : IPlantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PlantId { get; set; }
    /// <summary>"F4100801-M / 67": what is written on the sheet.</summary>
    public string Code { get; set; } = "";
    public string MachineType { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public string Kind { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Item : IPlantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PlantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// What the check sheets need to know about a portal user: employee id, designation, department, assigned shift
/// (null = General, sees all shifts), the engineer auto-filled on their sheets, and who approves their sheets.
/// The login itself (user name, password, roles) stays in the portal.
/// </summary>
public sealed class UserProfile : IPlantOwned
{
    public Guid UserId { get; set; }
    public Guid PlantId { get; set; }
    public string? EmployeeId { get; set; }
    public string Designation { get; set; } = "";
    public Guid? DepartmentId { get; set; }
    public string? ShiftCode { get; set; }
    public string? EngineerName { get; set; }
    public Guid? ApproverUserId { get; set; }
    /// <summary>False: the user is limited to the sheets mapped below. True: every sheet of the department.</summary>
    public bool AllSheets { get; set; }
    /// <summary>False: this user gets no Check Sheets emails.</summary>
    public bool ReceiveEmails { get; set; } = true;
    public DateTime UpdatedUtc { get; set; }
    public Guid? UpdatedBy { get; set; }
    public List<UserTemplate> Templates { get; set; } = new();
}

public sealed class UserTemplate
{
    public Guid UserId { get; set; }
    public Guid TemplateId { get; set; }
}

/// <summary>Which Check Sheets emails a plant sends, and the daily reminder of sheets waiting for approval.</summary>
public sealed class NotificationSettings : IPlantOwned
{
    public Guid PlantId { get; set; }
    /// <summary>To the approver when a sheet is submitted or resubmitted.</summary>
    public bool OnSubmitted { get; set; } = true;
    /// <summary>To the operator when a sheet is sent back, with the remark.</summary>
    public bool OnSentBack { get; set; } = true;
    /// <summary>To the operator when a sheet is approved.</summary>
    public bool OnApproved { get; set; }
    public bool ReminderEnabled { get; set; } = true;
    /// <summary>Sheets pending longer than this are listed in the reminder.</summary>
    public int ReminderAfterHours { get; set; } = 24;
    /// <summary>Plant local time of the daily reminder.</summary>
    public TimeOnly ReminderTime { get; set; } = new(9, 0);
    /// <summary>The plant-local day the last reminder went out (one per day).</summary>
    public DateOnly? LastReminderDate { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public Guid? UpdatedBy { get; set; }
}
