using PlantDigitalization.Modules.Production.Domain;

namespace PlantDigitalization.Demo;

/// <summary>Settings for a demo instance. Everything here is sample data; nothing is a real customer record.</summary>
public sealed class DemoOptions
{
    public const string SectionName = "Demo";

    public bool Enabled { get; set; }
    public string PlantCode { get; set; } = "GNA";
    public string PlantName { get; set; } = "Gear Plant";
    public string TimeZone { get; set; } = "Asia/Kolkata";
    /// <summary>Password for the sample users (admin, supervisor, operator1, operator2). From secrets.</summary>
    public string UserPassword { get; set; } = "";
    public int HistoryDays { get; set; } = 30;
    public bool Simulator { get; set; } = true;
    /// <summary>
    /// Machines (by name, e.g. "HOB-01") driven by a real Tracium IoT panel instead of the simulator.
    /// The panel publishes to tracium/GNA&lt;number&gt;/... on the demo's MQTT broker; every other machine stays simulated.
    /// </summary>
    public string[] LiveMachines { get; set; } = [];
    /// <summary>Machines whose check sheets the simulated operators leave open for 2.5 hours, so the presenter can fill them in.</summary>
    public string[] ChecksLeftOpen { get; set; } = ["HOB-01", "SHP-01"];
    /// <summary>Rejects are entered by hand against the job (as at GNA) rather than counted by the machine.</summary>
    public bool ManualRejects { get; set; } = true;
    /// <summary>The SAP plant the stand-in S/4HANA serves.</summary>
    public string SapPlant { get; set; } = "1100";
}

public sealed record DemoMachine(
    int Number, string Name, string Process, string Kind, string Model, string Signal, string WorkCenter,
    double CycleSeconds, string Line, string Board, int Row, int Column,
    /// <summary>Speed against standard: 0.9 means a part takes 1/0.9 of standard.</summary>
    double Pace, double MtbfMinutes, string? Weakness, string[] Materials)
{
    public string Device => $"GNA{Number:000}";
    public string Prefix => $"tracium/{Device}";
}

/// <summary>A gear plant as a demo customer would recognise it: hobbing, shaping, shaving and grinding, with turning and milling of blanks and housings.</summary>
public static class DemoPlant
{
    public static readonly (string Section, string Line, string Code)[] Lines =
    [
        ("Gear Cutting", "Hobbing & Shaping", "GC-1"),
        ("Gear Cutting", "Shaving & Grinding", "GC-2"),
        ("Machining", "Turning & Milling", "MC-1"),
        ("Machining", "Broaching & Drilling", "MC-2"),
    ];

    private const string Opc = "Controller via OPC UA · Tracium edge gateway";
    private const string Focas = "Fanuc FOCAS · Tracium edge gateway";
    private const string Mtc = "MTConnect · Tracium edge gateway";
    private const string Iot = "Tracium IoT panel · tower lamp, current & part sensor";

    public static readonly DemoMachine[] Machines =
    [
        new(1, "HOB-01", "Gear hobbing", MachineKinds.Cnc, "Liebherr LC 180 · Siemens 840D sl", Opc, "HOB01", 150, "GC-1", "Gear Cutting", 0, 0, 0.93, 115, null, ["GN-3104", "GN-3121"]),
        new(2, "HOB-02", "Gear hobbing", MachineKinds.Cnc, "Gleason Pfauter P 200 · Siemens 840D sl", Opc, "HOB02", 140, "GC-1", "Gear Cutting", 0, 1, 0.91, 105, null, ["GN-3302", "GN-3104"]),
        new(3, "HOB-03", "Gear hobbing", MachineKinds.Conventional, "Conventional hobbing machine", Iot, "HOB03", 210, "GC-1", "Gear Cutting", 0, 2, 0.84, 55, "breakdown", ["GN-3302", "GN-4410"]),
        new(4, "HOB-04", "Gear hobbing", MachineKinds.Conventional, "Conventional hobbing machine", Iot, "HOB04", 220, "GC-1", "Gear Cutting", 0, 3, 0.86, 70, null, ["GN-4410", "GN-3121"]),
        new(5, "SHP-01", "Gear shaping", MachineKinds.Cnc, "CNC gear shaper · Fanuc 0i-MF", Focas, "SHP01", 180, "GC-1", "Gear Cutting", 1, 0, 0.90, 95, null, ["GN-3510", "GN-3522"]),
        new(6, "SHP-02", "Gear shaping", MachineKinds.Conventional, "Conventional gear shaper", Iot, "SHP02", 240, "GC-1", "Gear Cutting", 1, 1, 0.83, 60, "operator", ["GN-3522", "GN-3510"]),
        new(7, "SHV-01", "Gear shaving", MachineKinds.Conventional, "Conventional gear shaving machine", Iot, "SHV01", 75, "GC-2", "Gear Cutting", 1, 2, 0.88, 65, null, ["GN-3121", "GN-3104"]),
        new(8, "GRD-01", "Gear grinding", MachineKinds.Cnc, "Reishauer RZ 260 · Siemens 840D sl", Opc, "GRD01", 200, "GC-2", "Gear Cutting", 1, 3, 0.92, 120, "quality", ["GN-3121", "GN-3302"]),
        new(9, "GRD-02", "Cylindrical grinding", MachineKinds.Conventional, "Conventional cylindrical grinder", Iot, "GRD02", 120, "GC-2", "Gear Cutting", 1, 4, 0.87, 75, null, ["GN-2203", "GN-2210"]),
        new(10, "TRN-01", "CNC turning", MachineKinds.Cnc, "Ace Jobber XL · Fanuc 0i-TF", Focas, "TRN01", 95, "MC-1", "Machining", 0, 0, 0.94, 110, null, ["GN-2101", "GN-2203"]),
        new(11, "TRN-02", "CNC turning", MachineKinds.Cnc, "LMW Smarturn · Fanuc 0i-TF", Focas, "TRN02", 90, "MC-1", "Machining", 0, 1, 0.92, 100, null, ["GN-2210", "GN-2101"]),
        new(12, "TRN-03", "CNC turning", MachineKinds.Cnc, "CNC lathe · Siemens 828D", Opc, "TRN03", 110, "MC-1", "Machining", 0, 2, 0.90, 95, null, ["GN-2203", "GN-2210"]),
        new(13, "VMC-01", "Vertical machining", MachineKinds.Cnc, "BFW VMC · Fanuc 0i-MF", Focas, "VMC01", 160, "MC-1", "Machining", 1, 0, 0.91, 100, null, ["GN-5101", "GN-5120"]),
        new(14, "VMC-02", "Vertical machining", MachineKinds.Cnc, "VMC · Mitsubishi M80", Mtc, "VMC02", 175, "MC-1", "Machining", 1, 1, 0.89, 80, "material", ["GN-5120", "GN-5101"]),
        new(15, "BRC-01", "Broaching", MachineKinds.Conventional, "Conventional broaching machine", Iot, "BRC01", 50, "MC-2", "Machining", 1, 2, 0.88, 70, null, ["GN-6101", "GN-2101"]),
        new(16, "DRL-01", "Radial drilling", MachineKinds.Conventional, "Radial drilling machine", Iot, "DRL01", 45, "MC-2", "Machining", 1, 3, 0.85, 60, null, ["GN-5120", "GN-6101"]),
    ];

    public static readonly Dictionary<string, string> Materials = new()
    {
        ["GN-2101"] = "Gear blank 32T – turned",
        ["GN-2203"] = "Input shaft – 4-speed gearbox",
        ["GN-2210"] = "Output shaft – 4-speed gearbox",
        ["GN-3104"] = "Spur gear 32T m2.5",
        ["GN-3121"] = "Helical gear 27T m3",
        ["GN-3302"] = "Pinion 18T m3",
        ["GN-3510"] = "Internal gear 54T",
        ["GN-3522"] = "Cluster gear 22/35T",
        ["GN-4410"] = "Ring gear 41T",
        ["GN-5101"] = "Gearbox housing – machined",
        ["GN-5120"] = "Bearing cover",
        ["GN-6101"] = "Spline hub",
    };

    public static readonly DowntimeReason[] Reasons =
    [
        new() { Code = "BRK-MEC", Name = "Breakdown – mechanical", Category = "Breakdown", Color = "#DC2626", SortOrder = 1 },
        new() { Code = "BRK-ELE", Name = "Breakdown – electrical / controller", Category = "Breakdown", Color = "#B91C1C", SortOrder = 2 },
        new() { Code = "BRK-HYD", Name = "Breakdown – hydraulic / coolant", Category = "Breakdown", Color = "#991B1B", SortOrder = 3 },
        new() { Code = "TOOL", Name = "Tool change (hob / cutter / insert)", Category = "Setup & changeover", Color = "#2563EB", SortOrder = 4 },
        new() { Code = "SETUP", Name = "Job setup / changeover", Category = "Setup & changeover", Color = "#1D4ED8", SortOrder = 5 },
        new() { Code = "QC-WAIT", Name = "Waiting for first-piece approval", Category = "Quality", Color = "#9333EA", SortOrder = 6 },
        new() { Code = "QC-REWORK", Name = "Quality problem / rework", Category = "Quality", Color = "#7E22CE", SortOrder = 7 },
        new() { Code = "MAT", Name = "Material / blanks not available", Category = "Material", Color = "#D97706", SortOrder = 8 },
        new() { Code = "CRANE", Name = "Waiting for crane / handling", Category = "Material", Color = "#B45309", SortOrder = 9 },
        new() { Code = "OPR", Name = "Operator not available", Category = "Manpower", Color = "#0891B2", SortOrder = 10 },
        new() { Code = "POWER", Name = "Power / air supply failure", Category = "Utilities", Color = "#475569", SortOrder = 11 },
        new() { Code = "PM", Name = "Preventive maintenance", Category = "Planned", Color = "#16A34A", IsPlanned = true, SortOrder = 12 },
        new() { Code = "NOPLAN", Name = "No production plan", Category = "Planned", Color = "#15803D", IsPlanned = true, SortOrder = 13 },
        new() { Code = "MEET", Name = "Meeting / training", Category = "Planned", Color = "#166534", IsPlanned = true, SortOrder = 14 },
    ];

    public static List<ShiftDefinition> Shifts(Guid plantId) =>
    [
        new() { PlantId = plantId, Code = "A", Name = "Shift A (06:00–14:00)", StartMinute = 6 * 60, DurationMinutes = 480, BreakOffsetMinutes = 240, BreakMinutes = 30, SortOrder = 1 },
        new() { PlantId = plantId, Code = "B", Name = "Shift B (14:00–22:00)", StartMinute = 14 * 60, DurationMinutes = 480, BreakOffsetMinutes = 240, BreakMinutes = 30, SortOrder = 2 },
        new() { PlantId = plantId, Code = "C", Name = "Shift C (22:00–06:00)", StartMinute = 22 * 60, DurationMinutes = 480, BreakOffsetMinutes = 240, BreakMinutes = 30, SortOrder = 3 },
    ];

    public static readonly string[] Operators = ["Ramesh Kumar", "Gurpreet Singh", "Sunil Yadav", "Harjeet Kaur", "Manoj Sharma", "Balwinder Singh"];

    public static readonly Dictionary<string, string[]> Comments = new()
    {
        ["BRK-MEC"] = ["Hob arbor bearing noisy, replaced", "Indexing problem, maintenance called", "Tailstock not clamping"],
        ["BRK-ELE"] = ["Spindle drive alarm, reset by maintenance", "Proximity sensor faulty", "Controller alarm 1010"],
        ["BRK-HYD"] = ["Coolant pump tripped", "Hydraulic oil leak at chuck", "Low hydraulic pressure"],
        ["TOOL"] = ["Hob changed, worn", "Insert changed", "Shaper cutter resharpened"],
        ["SETUP"] = ["Changeover to new part", "Fixture change", "Program and offsets set"],
        ["QC-WAIT"] = ["Waiting for gear tester report", "First piece sent to QC lab", "PPAP sample check"],
        ["QC-REWORK"] = ["Profile out of tolerance, offsets corrected", "Burr found, deburring", "Runout high on 3 pcs"],
        ["MAT"] = ["Blanks not received from turning", "Bar stock shortage", "Heat-treated lot pending"],
        ["CRANE"] = ["Crane busy in next bay", "Bin trolley not available"],
        ["OPR"] = ["Operator on second machine", "Operator absent, reallocated"],
        ["POWER"] = ["Power dip, machine reset", "Compressed air pressure low"],
        ["PM"] = ["Weekly PM as per schedule"],
    };
}
