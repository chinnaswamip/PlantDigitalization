using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.CheckSheets.Domain;

namespace PlantDigitalization.Modules.CheckSheets.Data;

/// <summary>
/// The standard masters, transcribed from the customer-approved portal (YKK_Plant_Portal-V-final.html), which in turn
/// was transcribed from the scanned forms (1234_001.pdf) and the IVAF 25 waste workbook. Seeding only adds what is
/// missing (by key), so administrators' later changes are never overwritten.
/// </summary>
public static class MasterData
{
    private const string Dept = "VISLON ASSEMBLY";
    private const string TitleAdj = "QUALITY CHECK SHEET - AFTER ADJUSTMENT CROSS CHECKED BY E1 & Above";
    private const string TitleQc = "QUALITY CHECK SHEET";

    private static readonly string[] NoteStd =
    {
        "Whenever readings are found out of standard, take suitable corrective action before production of lot & record on the back of this checksheet.",
        "✓ - OK, ✗ - Value out of standard / not OK (reason recorded). After repair, update the record in Machine Breakdown Sheet.",
    };

    private static readonly string[] NoteImg =
    {
        "Whenever readings are found out of standard, take suitable corrective action before production of lot & record on the back of this checksheet in format.",
        "Image inspection sheet to be verified by Section Incharge / Manager once a month (1st week of every month).",
        "✓ - OK, ✗ - Value out of standard / not OK (reason recorded). After repair, update the record in Machine Breakdown Sheet.",
    };

    public static readonly (string Code, string Name, string Icon)[] Categories =
    {
        ("QUALITY", "Quality", "clipboard"), ("ATTRIBUTE", "Attribute", "list"), ("INSPECTION", "Inspection", "search"),
        ("BREAKDOWN", "Breakdown", "alert"), ("WASTE", "Waste", "trash"),
    };

    public static readonly (string Code, string Label)[] BreakdownCategories =
    {
        ("S", "Sensor"), ("P", "Pneumatic"), ("H", "Hydraulic"), ("E", "Electrical"), ("M", "Mechanical"), ("O", "Others"),
    };

    public static readonly (int N, string Name, string? Sub, string Resp)[] WasteCategories =
    {
        (1, "Operational defects", "Human Error", "Operator"),
        (2, "Returned defects", null, "Manager"),
        (3, "Material defects", "Chain problem", "Manager"),
        (4, "Maladjustment defects", "M/C Waste", "Engineer"),
        (5, "MC breakdown defects", null, "Engineer"),
        (6, "Inspection waste", "QC Waste", "Operator"),
        (7, "Replacement Waste", "G.Tape Joint", "Operator"),
        (8, "Start up/Stoppage Wastes", "First & Last pcs.", "Operator"),
        (9, "Trial production Wastes", "M/C Trial", "Engineer"),
        (10, "Surplus products", "Excess pcs.", "Operator"),
    };

    public static readonly (string Text, bool Detail)[] NotOkReasons =
    {
        ("Value out of standard / not OK", false), ("Damage / defect observed", false), ("Machine setting / adjustment required", false),
        ("Material / part problem", false), ("Cleaning required / foreign material", false), ("Sensor / camera not working", false),
        ("Safety device not working", false), ("Other (write details)", true),
    };

    public static readonly (string Text, bool Detail)[] OutOfStandardReasons =
    {
        ("Die / tool wear", false), ("Machine setting / adjustment required", false), ("Material / chain variation", false),
        ("Slider / part defect", false), ("Measurement re-checked — confirmed", false), ("Other (explain in remarks)", true),
    };

    // ------------------------------------------------------------------------------- template builders

    private sealed record P(string Name, string Freq = Frequencies.Daily, string? Local = null, string Type = PointTypes.Check,
        string? Unit = null, decimal? Min = null, decimal? Max = null);

    private sealed record S(string Key, string Title, string Role, bool Optional, P[] Points);

    private sealed record Spec(string Label, decimal Nominal, decimal Plus, decimal Minus, decimal ScaleMin, decimal ScaleMax, decimal Step = 0.01m);

    private sealed record T(string Key, string Code, string Wef, string Category, string Name, S[] Sections)
    {
        public string Kind { get; init; } = FormKinds.Grid;
        public string Title { get; init; } = TitleAdj;
        public string PrintedDept { get; init; } = Dept;
        public string? Item { get; init; }
        public string? Mc { get; init; }
        public bool ShiftBased { get; init; } = true;
        public string Symbols { get; init; } = SymbolModes.Shift;
        public bool CheckedBy { get; init; } = true;
        public string? CheckedByLabel { get; init; }
        public bool Production { get; init; } = true;
        public bool SignE1 { get; init; } = true;
        public bool LineIncharge { get; init; }
        public bool McNoSeparate { get; init; }
        public bool HideItem { get; init; }
        public bool ItemRow { get; init; }
        public string[] Signoff { get; init; } = { "DEPT.MGR.", "QUALITY INCHARGE" };
        public string[] Notes { get; init; } = NoteStd;
        public Spec? Spec { get; init; }
    }

    private static P[] PtsAt(string freq, params string[] names) => names.Select(n => new P(n, freq)).ToArray();
    private static P[] Pts(params string[] names) => PtsAt(Frequencies.Daily, names);
    private static S Op(P[] points, string? title = null) => new("op", title ?? "CHECK POINTS (Operators)", "Operator", false, points);
    private static S Eng(P[] points, string? title = null) => new("engg", title ?? "ENGG. CHECK POINTS (DATE/SIGN)", "Engineer", true, points);

    private static P[] OpTs(string twist) => Pts("TOP STOP POSITION", "TOP STOP SHAPE / BARI", "TOP STOP COLOUR", "SLIDER FUNCTION",
        "CUT POSITION", "CUT SHAPE / EXTENSION", "TAPE TWIST CHECK - 01 PC " + twist);
    private static readonly P[] OpCord = Pts("POSITION/SHAPE", "CORD DAMAGE", "VISUAL CHECK", "ELEMENT DAMAGE", "ROLLER MARK", "PUNCH POSITION");
    private static readonly P[] OpA15 = Pts("LENGTH", "SPACE PORTION", "REMAINING ELEMENTS", "TAPE DAMAGE", "CORD DAMAGE", "ELEMENT DAMAGE / BARI", "HORN & ANVIL CLEAN (BY AIR)");
    private static readonly P[] EngA15 = PtsAt(Frequencies.Weekly, "DIE SET FUNCTION", "HORN & ANVIL CLEAN (BY BRUSH)", "HORN FOREIGN MATERIAL CHECK");
    private static readonly P[] EngTsCh =
    {
        new("SLIDER CAMERA ON/OFF & FUNCTION (CHECK WITH DUMMY SLIDER)"), new("CH. GUIDE POSI. SENSOR", Frequencies.Weekly),
        new("SLIDER SENSOR", Frequencies.Weekly), new("VACUUM FILTER CLEAN", Frequencies.Monthly), new("PANEL FAN FILTER CLEAN", Frequencies.Monthly),
    };
    private static readonly P[] EngBottom = { new("BOTTOM STOP CAMERA ON/OFF & FUNCTION"), new("CH. GUIDE POSI. SENSOR", Frequencies.Weekly) };
    private static readonly P[] Gripper = { new("GRIPPER POSITION", Frequencies.Weekly) };

    /// <summary>The 20 controlled documents in menu order (category, then the order of the approved portal).</summary>
    private static T[] Templates() => new[]
    {
        // ---------- QUALITY: top stop thickness
        new T("ivaf05", "IVAF 05/04", "01/08/2023", "QUALITY", "5VS — Top Stop Thickness",
            new[] { Op(OpTs("(OPEN & MOVABLE)")), Eng(new P[] { new("SLIDER CAMERA ON/OFF & FUNCTION (CHECK WITH DUMMY SLIDER)"), new("TOP STOP CAMERA ON/OFF & FUNCTION"),
                new("SLIDER SENSOR", Frequencies.Weekly), new("VACUUM FILTER CLEAN", Frequencies.Monthly), new("PANEL FAN FILTER CLEAN", Frequencies.Monthly) }) })
            { Item = "5VS", ItemRow = true, Spec = new("TOP STOP THICKNESS", 2.58m, 0.08m, 0.08m, 2.50m, 2.66m) },
        new T("ivaf03", "IVAF 03/04", "01/08/2023", "QUALITY", "3VS — Top Stop Thickness", new[] { Op(OpTs("(ONLY OPEN)")), Eng(EngTsCh) })
            { Title = TitleQc, Item = "3VS", Spec = new("TOP STOP THICKNESS", 2.27m, 0.08m, 0.08m, 2.19m, 2.35m), Notes = NoteImg },
        new T("ivaf10", "IVAF 10/04", "01/08/2023", "QUALITY", "08VS C/O/M — Top Stop Thickness", new[] { Op(OpTs("(OPEN & MOVABLE)")), Eng(EngTsCh) })
            { Item = "08VS C/O/M", Mc = "F65", ItemRow = true, Spec = new("TOP STOP THICKNESS", 3.00m, 0.10m, 0.10m, 2.90m, 3.10m) },
        // ---------- QUALITY: bottom stop thickness
        new T("ivaf02", "IVAF 02/02", "01/03/2023", "QUALITY", "3VSC — Bottom Stop Thickness",
            new[] { Op(Pts("BOTTOM STOP SHAPE", "BOTTOM STOP POSITION", "ELEMENT DAMAGE", "B/S COLOR", "EXTRA PORTION")), Eng(EngBottom) })
            { Title = TitleQc, Item = "3VSC", Mc = "F41", Spec = new("BOTTOM STOP THICKNESS", 2.30m, 0.10m, 0.10m, 2.20m, 2.40m), Notes = NoteImg },
        new T("ivaf04", "IVAF 04/02", "01/03/2023", "QUALITY", "5VSC — Bottom Stop Thickness",
            new[] { Op(Pts("BOTTOM STOP SHAPE", "BOTTOM STOP POSITION", "ELEMENT DAMAGE", "B/S COLOR", "EXTRA PORTION / BARI")), Eng(EngBottom) })
            { Item = "5VSC", Spec = new("BOTTOM STOP THICKNESS", 2.60m, 0.10m, 0.10m, 2.50m, 2.70m) },
        new T("ivaf08", "IVAF 08/01", "01/03/2023", "QUALITY", "8VSC — Bottom Stop Thickness", new[] { Op(Pts("B.S. POSITION", "B.S. SHAPE")), Eng(Gripper) })
            { Item = "8VSC", Mc = "F63", Spec = new("BOTTOM STOP THICKNESS", 2.95m, 0.10m, 0.10m, 2.85m, 3.05m) },
        // ---------- QUALITY: insert & retainer pin thickness
        new T("ivaf14", "IVAF 14/02", "01/03/2023", "QUALITY", "3VSO — Insert & Retainer Pin Thickness",
            new[] { Op(Pts("OPEN PARTS POSITION", "OPEN PARTS SHAPE", "OPEN PARTS COLOUR", "TAPE TWIST CHECK", "JOINING", "ELEMENT DAMAGE")), Eng(Gripper) })
            { Item = "3VSO", Mc = "F63", Spec = new("INSERT & RETAINER PIN THICKNESS", 2.35m, 0.05m, 0.10m, 2.25m, 2.40m) },
        new T("ivaf13", "IVAF 13/03", "01/03/2023", "QUALITY", "5VS — Insert & Retainer Pin Thickness",
            new[] { Op(Pts("OPEN PARTS COLOUR", "OPEN PARTS SHAPE", "OPEN PARTS POSITION", "TAPE TWIST CHECK", "JOINING", "ELEMENT DAMAGE")),
                Eng(new P[] { new("CAMERA ON/OFF & FUNCTION"), new("GRIPPER POSITION", Frequencies.Weekly) }) })
            { Item = "5VS", Mc = "F63", Spec = new("INSERT & RETAINER PIN THICKNESS", 2.65m, 0.05m, 0.10m, 2.55m, 2.70m) },
        new T("ivaf09", "IVAF 09/02", "01/03/2023", "QUALITY", "8VS — Insert & Retainer Pin Thickness",
            new[] { Op(Pts("OPEN PARTS POSITION", "OPEN PARTS DAMAGE", "OPEN PARTS COLOUR", "ELEMENT DAMAGE", "TAPE TWIST CHECK", "JOINING DEFECT")), Eng(Gripper) })
            { Item = "8VS", Mc = "F63", Spec = new("INSERT & RETAINER PIN THICKNESS", 3.00m, 0.10m, 0.10m, 2.90m, 3.10m) },
        // ---------- QUALITY: cord thickness
        new T("ivaf12", "IVAF 12/01", "01/03/2023", "QUALITY", "3VSO — Cord Thickness", new[] { Op(OpCord) })
            { Item = "3VSO", Spec = new("CORD THICKNESS", 1.25m, 0.05m, 0.05m, 1.20m, 1.30m) },
        new T("ivaf11", "IVAF 11/01", "01/03/2023", "QUALITY", "5VSO — Cord Thickness", new[] { Op(OpCord) })
            { Item = "5VSO", Spec = new("CORD THICKNESS", 1.45m, 0.05m, 0.05m, 1.40m, 1.50m) },
        new T("ivaf07", "IVAF 07/01", "01/03/2023", "QUALITY", "8VSO/M — Cord Thickness", new[] { Op(OpCord) })
            { Item = "8VSO/M", Mc = "F64", Spec = new("CORD THICKNESS", 1.50m, 0.05m, 0.05m, 1.45m, 1.55m) },
        // ---------- QUALITY: slider tape path
        new T("ivaf17", "IVAF 17/01", "30/03/2026", "QUALITY", "Slider Tape Path (M/C F16)",
            new[] { Op(Pts("SLIDER SHAPE", "EXTRA PORTION", "SLIDER DAMAGE", "LOW INJECTION", "MANUAL OPEN / CLOSE", "RUNNER CUTTING"), "CHECK POINTS (A1-A5)"),
                Eng(new P[] { new("DIE SET FUNCTION (INJECTION / SENSOR)", Frequencies.Weekly) }, "ENGG. CHECK POINTS (DATE/SIGN) (E1 & ABOVE)") })
            { Title = TitleQc, Mc = "F16", McNoSeparate = true, Spec = new("SLIDER TAPE PATH", 0.60m, 0.08m, 0.08m, 0.52m, 0.68m, 0.02m) },
        // ---------- ATTRIBUTE (A1–A5)
        new T("ivaf01", "IVAF 01/04", "01/08/2025", "ATTRIBUTE", "Quality Check Sheet — A1–A5 with E1 Safety Checks",
            new[] { Op(OpA15, "CHECK POINTS (A1-A5)"), Eng(EngA15),
                new S("e1", "CHECK POINTS (E1 & ABOVE)", "E1 & Above", true, new P[]
                {
                    new("AIR PRESSURE (4 - 5) Kgf/cm²", Type: PointTypes.Number, Unit: "Kgf/cm²", Min: 4, Max: 5),
                    new("TEMPERATURE RANGE (185 +15 -15)", Type: PointTypes.Number, Unit: "°C", Min: 170, Max: 200),
                    new("SAFETY COVER"), new("SAFETY SENSORS"), new("SAFETY DOOR"), new("ROTATING PARTS COVER"),
                }) })
            { Title = TitleQc, McNoSeparate = true, Production = false },
        new T("ivaf06", "IVAF 06/03", "03/10/2023", "ATTRIBUTE", "After Adjustment — A1–A5 (each shift 01 time)",
            new[] { Op(OpA15, "CHECK POINTS (A1-A5) * Each shift 01 time *"), Eng(EngA15, "ENGG. CHECK POINTS (DATE/SIGN) (E1 & ABOVE)") })
            { Mc = "F", McNoSeparate = true },
        // ---------- INSPECTION
        new T("ivaf36", "IVAF 36/01", "01/03/2023", "INSPECTION", "Cooling Fan & Filter Mat of Electrical Panel",
            new[] { new S("engg", "ENGINEER CHECK POINTS (E1 & ABOVE)", "Engineer", false, new P[]
            {
                new("CHECK THE FILTER MAT CLEANING", Frequencies.Weekly), new("FAN START WHEN POWER SWITCH IS ON"),
                new("RUNNING SMOOTHLY / CONSTANT SPEED"), new("ANY ABNORMAL SOUND / VIBRATION"),
            }) })
        {
            Title = "CHECK SHEET FOR COOLING FAN & FILTER MAT OF ELECTRICAL PANEL OF MACHINE", PrintedDept = "VS ASSEMBLY", ShiftBased = false,
            Symbols = SymbolModes.Ok, CheckedBy = false, Production = false, Signoff = new[] { "DEPT.MGR." },
            Notes = new[] { "After repair update the record in Machine Breakdown Sheet.", "Changing frequency of Filter mat - Yearly or when damage / dirty." },
        },
        new T("ivsf84", "IVSF 84/00", "05/03/2026", "INSPECTION", "Daily Inspection — 5S, Slider Drop, Inspection Area",
            new[] { new S("area", "MAIN AREAS", "Operator", false, Pts("WEIGHING AREA", "CONVEYOR AREA", "DEFECTIVE PRODUCT TRAY", "COVER")) })
        {
            Kind = FormKinds.FiveS, Title = "Daily Inspection Check Sheet (5S, Slider Drop, Inspection Area)", Symbols = SymbolModes.OkNg, HideItem = true,
            Production = false, SignE1 = false, LineIncharge = true, CheckedByLabel = "Operator", Signoff = new[] { "DEPARTMENT MANAGER" },
            Notes = new[]
            {
                "Status in Evaluation column: \"OK\" or \"NG\" (auto-evaluated — NG if any main area is NG).",
                "Reference photos on the paper form: ① Weighing Area ② Conveyor Area ③ Defective Product Tray ④ Cover.",
            },
        },
        new T("slider", "IVAF 26/04", "02/12/2024", "INSPECTION", "Slider Changing Record",
            new[] { new S("points", "Check Points (removal of old sliders)", "Operator & Line Incharge", false, new P[]
            {
                new("Parts Feeder Bowl", Local: "पार्ट्स फीडर बाउल"), new("Parts Feeder Conveyor", Local: "पार्ट्स फीडर कनवेयर"),
                new("Slider Chute", Local: "स्लाइडर च्यूट"), new("Slider Drop Box", Local: "स्लाइडर गिरने का बॉक्स"),
                new("Slider Pocket", Local: "स्लाइडर पोकेट"), new("Slider Gripper", Local: "स्लाइडर ग्रिपर"), new("Slider Hook", Local: "स्लाइडर हुक"),
                new("Slider Holder", Local: "स्लाइडर होल्डर"), new("Discharge Conveyor", Local: "डिस्चार्ज कनवेयर"),
                new("Packing Table", Local: "पैकिंग टेबल"), new("Floor (3 places)", Local: "फ्लोर (3 जगह)"),
            }) })
        {
            Kind = FormKinds.Slider, Title = "SLIDER CHANGING RECORD SHEET ..... LOGO SLIDER ↔ LOGO SLIDER", ShiftBased = false, Symbols = SymbolModes.Ok,
            CheckedBy = false, Production = false, SignE1 = false, Signoff = Array.Empty<string>(), Notes = Array.Empty<string>(),
        },
        // ---------- BREAKDOWN
        new T("breakdown", "IVAF 32/01", "10/03/2022", "BREAKDOWN", "Machine Breakdown Sheet", Array.Empty<S>())
        {
            Kind = FormKinds.Breakdown, Title = "MACHINE BREAKDOWN SHEET", ShiftBased = false, Symbols = SymbolModes.Ok, CheckedBy = false,
            Production = false, SignE1 = false, Signoff = Array.Empty<string>(),
            Notes = new[] { "Minor below 15 min · Medium 15 to 45 min · Major above 45 min.", "Each entry rolls up into the Breakdown / PM Record (master log)." },
        },
        // ---------- WASTE
        new T("waste", "IVAF 25/01", "01/04/2019", "WASTE", "Daily Waste Record", Array.Empty<S>())
        {
            Kind = FormKinds.Waste, Title = "DAILY WASTE RECORD", PrintedDept = "VS Assembly", Symbols = SymbolModes.Ok, CheckedBy = false,
            Production = false, SignE1 = false,
            Signoff = new[] { "SECTION OPERATOR <1/6/7/8/10>", "SECTION ENGINEER <4/5/9>", "SECTION MANAGER <2/3>" },
            Notes = new[] { "Responsibility for entry: Section Operator — categories 1, 6, 7, 8, 10 · Section Engineer — 4, 5, 9 · Section Manager — 2, 3." },
        },
    };

    /// <summary>The machine master of the approved portal (M/C type, M/C Sr. No., type).</summary>
    public static readonly (string Type, string Sr, string Kind)[] Machines =
    {
        ("F4100801-M", "67", "CLOSE DEVELOP"), ("F4100801-M", "68", "CLOSE DEVELOP"), ("F4100801-M", "85", "CLOSE DEVELOP"),
        ("F6200101-M", "402", "CLOSE DEVELOP"), ("F6200101-M", "403", "CLOSE DEVELOP"), ("F6200101-M", "34", "CLOSE DEVELOP"),
        ("F6401007-M", "3", "OPEN DEVELOP"), ("F6401007-M", "4", "OPEN DEVELOP"), ("F6401007-M", "6", "OPEN DEVELOP"),
        ("F6301107-M", "3", "OPEN DEVELOP"), ("F6301107-M", "4", "OPEN DEVELOP"), ("F6301107-M", "6", "OPEN DEVELOP"),
        ("F6200407-M", "13", "OPEN DEVELOP"), ("F6200407-M", "14", "OPEN DEVELOP"), ("F6200407-M", "16", "OPEN DEVELOP"),
        ("F64008E2-M", "89", "MODULE"), ("F64008E2-M", "59", "MODULE"), ("F64008E2-M", "38", "MODULE"), ("F64008E2-M", "25", "MODULE"),
        ("F64008E2-M", "75", "MODULE"), ("F64008E2-M", "87", "MODULE"),
        ("F63010E2-M", "95", "MODULE"), ("F63010E2-M", "62", "MODULE"), ("F63010E2-M", "37", "MODULE"), ("F63010E2-M", "32", "MODULE"),
        ("F63010E2-M", "78", "MODULE"), ("F63010E2-M", "94", "MODULE"),
        ("F65011E3-M", "78", "MODULE"), ("F65011E3-M", "51", "MODULE"), ("F65011E3-M", "29", "MODULE"), ("F65011E3-M", "19", "MODULE"),
        ("F65011E3-M", "65", "MODULE"), ("F65011E3-M", "79", "MODULE"),
    };

    public static readonly string[] Items = { "3VS", "3VSO", "3VSC", "5VS", "5VSO", "5VSC", "8VS", "8VSO/M", "8VSC", "08VS C/O/M" };

    public static readonly (string Code, string Start, string End, string Symbol)[] Shifts =
    {
        ("A", "06:00", "14:00", "√"), ("B", "14:00", "22:00", "○"), ("C", "22:00", "06:00", "△"),
    };

    // ------------------------------------------------------------------------------- seeding

    /// <summary>Adds the global masters that are missing. Safe to run at every start.</summary>
    public static async Task SeedGlobalAsync(CheckSheetsDbContext db, DateTime now, CancellationToken ct)
    {
        var cats = await db.Categories.Select(c => c.Code).ToListAsync(ct);
        foreach (var (c, i) in Categories.Select((c, i) => (c, i)).Where(x => !cats.Contains(x.c.Code)))
            db.Categories.Add(new Category { Code = c.Code, Name = c.Name, Icon = c.Icon, SortOrder = i + 1 });

        var bds = await db.BreakdownCategories.Select(c => c.Code).ToListAsync(ct);
        foreach (var (c, i) in BreakdownCategories.Select((c, i) => (c, i)).Where(x => !bds.Contains(x.c.Code)))
            db.BreakdownCategories.Add(new BreakdownCategory { Code = c.Code, Label = c.Label, SortOrder = i + 1 });

        var wcs = await db.WasteCategories.Select(c => c.Number).ToListAsync(ct);
        foreach (var w in WasteCategories.Where(x => !wcs.Contains(x.N)))
            db.WasteCategories.Add(new WasteCategory { Number = w.N, Name = w.Name, SubLabel = w.Sub, Responsibility = w.Resp });

        var reasons = await db.Reasons.Select(r => r.Kind + "|" + r.Text).ToListAsync(ct);
        void AddReasons(string kind, (string Text, bool Detail)[] list)
        {
            foreach (var (r, i) in list.Select((r, i) => (r, i)).Where(x => !reasons.Contains(kind + "|" + x.r.Text)))
                db.Reasons.Add(new Reason { Kind = kind, Text = r.Text, RequiresDetail = r.Detail, SortOrder = i + 1 });
        }
        AddReasons(ReasonKinds.NotOk, NotOkReasons);
        AddReasons(ReasonKinds.OutOfStandard, OutOfStandardReasons);
        await db.SaveChangesAsync(ct);

        var keys = await db.Templates.Select(t => t.Key).ToListAsync(ct);
        foreach (var (t, order) in Templates().Select((t, i) => (t, i + 1)).Where(x => !keys.Contains(x.t.Key)))
            db.Templates.Add(Build(t, order, now));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Adds the standard plant masters (VS Assembly department with all 20 sheets, shifts, machines, items) to a plant that has none.</summary>
    public static async Task SeedPlantAsync(CheckSheetsDbContext db, Guid plantId, CancellationToken ct)
    {
        if (!await db.Shifts.AnyAsync(s => s.PlantId == plantId, ct))
            db.Shifts.AddRange(Shifts.Select((s, i) => new Shift
            {
                PlantId = plantId, Code = s.Code, StartTime = TimeOnly.Parse(s.Start), EndTime = TimeOnly.Parse(s.End), Symbol = s.Symbol, SortOrder = i + 1,
            }));
        if (!await db.Machines.AnyAsync(m => m.PlantId == plantId, ct))
            db.Machines.AddRange(Machines.Select((m, i) => new Machine
            {
                PlantId = plantId, Code = $"{m.Type} / {m.Sr}", MachineType = m.Type, SerialNo = m.Sr, Kind = m.Kind, SortOrder = i + 1,
            }));
        if (!await db.Items.AnyAsync(m => m.PlantId == plantId, ct))
            db.Items.AddRange(Items.Select((code, i) => new Item { PlantId = plantId, Code = code, Name = code, SortOrder = i + 1 }));
        if (!await db.Departments.AnyAsync(d => d.PlantId == plantId, ct))
        {
            var dept = new Department { PlantId = plantId, Code = "VS", Name = "Vislon (VS) Assembly", EngineerName = "Parveen Yadav", SortOrder = 1 };
            var ids = await db.Templates.Select(t => t.Id).ToListAsync(ct);
            dept.Templates.AddRange(ids.Select(id => new DepartmentTemplate { DepartmentId = dept.Id, TemplateId = id }));
            db.Departments.Add(dept);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A form with its first version, published, printed on the reproduction of its paper form. Version 1 shares the form's id.</summary>
    private static Template Build(T t, int order, DateTime now)
    {
        var tpl = new Template { Key = t.Key, CategoryCode = t.Category, FormKind = t.Kind, SortOrder = order, CreatedUtc = now, UpdatedUtc = now };
        var v = new TemplateVersion
        {
            Id = tpl.Id, TemplateId = tpl.Id, VersionNo = 1, Status = VersionStatuses.Published,
            DocCode = t.Code, Wef = DateOnly.ParseExact(t.Wef, "dd/MM/yyyy"), Title = t.Title, Name = t.Name,
            PrintedDepartment = t.PrintedDept, DefaultItem = t.Item, DefaultMachine = t.Mc, ShiftBased = t.ShiftBased,
            SymbolMode = t.Symbols, RequiresCheckedBy = t.CheckedBy, CheckedByLabel = t.CheckedByLabel, HasProduction = t.Production,
            HasE1Sign = t.SignE1, HasLineIncharge = t.LineIncharge, MachineNoSeparate = t.McNoSeparate, HideItem = t.HideItem, ItemRow = t.ItemRow,
            PrintLayout = PrintLayouts.PaperPrefix + t.Key, ChangeNote = "Approved paper form", CreatedUtc = now, PublishedUtc = now,
        };
        if (t.Spec is { } s)
            v.Spec = new TemplateSpec
            {
                TemplateVersionId = v.Id, Label = s.Label, Nominal = s.Nominal, PlusTolerance = s.Plus, MinusTolerance = s.Minus,
                ScaleMin = s.ScaleMin, ScaleMax = s.ScaleMax, Step = s.Step,
            };
        foreach (var (sec, si) in t.Sections.Select((x, i) => (x, i)))
        {
            var section = new TemplateSection { TemplateVersionId = v.Id, Key = sec.Key, Title = sec.Title, RoleLabel = sec.Role, IsOptional = sec.Optional, SortOrder = si + 1 };
            section.Points.AddRange(sec.Points.Select((p, pi) => new TemplatePoint
            {
                SectionId = section.Id, Name = p.Name, LocalName = p.Local, Frequency = p.Freq, InputType = p.Type, Unit = p.Unit,
                MinValue = p.Min, MaxValue = p.Max, SortOrder = pi + 1,
            }));
            v.Sections.Add(section);
        }
        v.Notes.AddRange(t.Notes.Select((n, i) => new TemplateNote { TemplateVersionId = v.Id, Text = n, SortOrder = i + 1 }));
        v.SignoffRoles.AddRange(t.Signoff.Select((r, i) => new TemplateSignoffRole { TemplateVersionId = v.Id, RoleLabel = r, SortOrder = i + 1 }));
        tpl.Versions.Add(v);
        return tpl;
    }
}
