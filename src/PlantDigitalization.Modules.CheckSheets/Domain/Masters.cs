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

/// <summary>A controlled check-sheet document (IVAF 05/04 …). Its structure is sections → points, plus an optional measurement spec.</summary>
public sealed class Template
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Stable key used by the printed paper layout and links: "ivaf05", "slider", "waste" …</summary>
    public string Key { get; set; } = "";
    public string DocCode { get; set; } = "";
    public DateOnly Wef { get; set; }
    public string Title { get; set; } = "";
    public string Name { get; set; } = "";
    public string CategoryCode { get; set; } = "";
    public string FormKind { get; set; } = FormKinds.Grid;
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
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedUtc { get; set; }

    public TemplateSpec? Spec { get; set; }
    public List<TemplateSection> Sections { get; set; } = new();
    public List<TemplateNote> Notes { get; set; } = new();
    public List<TemplateSignoffRole> SignoffRoles { get; set; } = new();
}

/// <summary>The measured characteristic of a quality sheet: nominal, tolerances and the printed scale.</summary>
public sealed class TemplateSpec
{
    public Guid TemplateId { get; set; }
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
    public Guid TemplateId { get; set; }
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
    public Guid TemplateId { get; set; }
    public int SortOrder { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>Monthly sign-off boxes printed on the sheet (DEPT. MGR., QUALITY INCHARGE …).</summary>
public sealed class TemplateSignoffRole
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TemplateId { get; set; }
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
    public DateTime UpdatedUtc { get; set; }
    public Guid? UpdatedBy { get; set; }
    public List<UserTemplate> Templates { get; set; } = new();
}

public sealed class UserTemplate
{
    public Guid UserId { get; set; }
    public Guid TemplateId { get; set; }
}
