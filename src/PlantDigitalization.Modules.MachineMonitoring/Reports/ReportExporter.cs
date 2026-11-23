using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace PlantDigitalization.Modules.MachineMonitoring.Reports;

public sealed record ExportHeader(string CustomerName, string PlantName, string ProductCredit, string GeneratedBy, string Filter);

/// <summary>Excel and CSV versions of the period report, with the same figures as the screen.</summary>
public static class ReportExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string StatusLabel(string status) => status switch
    {
        "running" => "Running",
        "warning" => "Warning",
        "stopped" => "Stopped",
        "idle" => "Idle",
        _ => "Offline",
    };

    private static readonly Dictionary<string, string> BandLabels = new()
    {
        ["lt5"] = "Under 5 min", ["5to15"] = "5 to 15 min", ["15to30"] = "15 to 30 min",
        ["30to60"] = "30 to 60 min", ["60to120"] = "1 to 2 hours", ["gt120"] = "Over 2 hours",
    };

    private static string Local(DateTime? utc, TimeZoneInfo tz, string format) =>
        utc is { } t ? TimeZoneInfo.ConvertTimeFromUtc(t, tz).ToString(format, Inv) : "";

    private static string TimeOfDay(double? minutes) =>
        minutes is { } m ? $"{(int)(m / 60):00}:{(int)(m % 60):00}" : "";

    private static string Period(PeriodReport r) =>
        r.From == r.To ? r.From.ToString("dddd, d MMMM yyyy", Inv) : $"{r.From.ToString("d MMM yyyy", Inv)} to {r.To.ToString("d MMM yyyy", Inv)} ({r.DayCount} days)";

    private static readonly string[] MachineColumns =
    {
        "Machine No", "Machine", "Layouts", "Current Status", "Days Worked", "Running Hours", "Stopped Hours", "Idle Hours", "Offline Hours",
        "Uptime %", "Previous Uptime %", "Stops", "Previous Stops", "Starts", "Avg Run Between Stops (min)", "Avg Time to Restart (min)",
        "Short Stops (<5 min)", "Short Stop Hours", "Longest Stop (min)", "Avg First Run", "Avg Last Run", "Monitored %", "Dropouts",
    };

    private static object?[] MachineRow(MachinePeriod m) => new object?[]
    {
        m.MachineNumber, m.DisplayName, string.Join(", ", m.Layouts), StatusLabel(m.CurrentStatus), m.DaysWorked,
        Math.Round(m.RunningHours, 2), Math.Round(m.StoppedHours, 2), Math.Round(m.IdleHours, 2), m.MonitoredPercent is null ? null : Math.Round(m.OfflineHours, 2),
        m.RunningHours + m.StoppedHours > 0 ? m.UptimePercent : null, m.PreviousUptimePercent, m.Stops, m.PreviousStops, m.Starts,
        m.MtbfMinutes, m.MttrMinutes, m.ShortStops, m.ShortStopHours, m.LongestStopMinutes,
        TimeOfDay(m.AvgFirstRunMinutes), TimeOfDay(m.AvgLastRunMinutes), m.MonitoredPercent, m.Dropouts,
    };

    private static readonly string[] DayColumns =
    {
        "Date", "Machine No", "Machine", "Layouts", "Worked", "Running Hours", "Stopped Hours", "Idle Hours", "Offline Hours",
        "Uptime %", "Stops", "First Run", "Last Run",
    };

    private static IEnumerable<object?[]> DayRows(PeriodReport r, TimeZoneInfo tz) =>
        r.Machines.SelectMany(m => m.Days.Select(d => new object?[]
        {
            d.Date.ToString("yyyy-MM-dd", Inv), m.MachineNumber, m.DisplayName, string.Join(", ", m.Layouts), d.DidWork ? "Yes" : "No",
            d.RunningHours, d.StoppedHours, d.IdleHours, d.HasConnectivityData ? d.OfflineHours : null,
            d.RunningHours + d.StoppedHours > 0 ? d.UptimePercent : null, d.Stops,
            Local(d.FirstRunUtc, tz, "HH:mm"), Local(d.LastRunUtc, tz, "HH:mm"),
        })).OrderBy(row => (string)row[0]!).ThenBy(row => (int)row[1]!);

    public static byte[] ToExcel(PeriodReport r, ExportHeader header, TimeZoneInfo tz)
    {
        using var wb = new XLWorkbook();
        var summary = wb.Worksheets.Add("Summary");
        summary.Cell(1, 1).Value = "Machine Performance Report";
        summary.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);

        var info = new (string, object?)[]
        {
            ("Customer", header.CustomerName), ("Plant", header.PlantName), ("Period", Period(r)),
            ("Compared with", r.PreviousFrom == r.PreviousTo ? r.PreviousFrom.ToString("d MMM yyyy", Inv) : $"{r.PreviousFrom.ToString("d MMM yyyy", Inv)} to {r.PreviousTo.ToString("d MMM yyyy", Inv)}"),
            ("Window", r.IsLive ? $"To {Local(r.ClampUtc, tz, "HH:mm")} today (so far); the comparison stops at the same time of day" : "Whole days, midnight to midnight"),
            ("Selection", header.Filter), ("Time zone", r.TimeZone),
        };
        var row = 3;
        foreach (var (k, v) in info)
        {
            summary.Cell(row, 1).Value = k;
            summary.Cell(row, 1).Style.Font.SetBold();
            summary.Cell(row++, 2).Value = XLCellValue.FromObject(v);
        }

        row++;
        summary.Cell(row, 1).Value = "Measure"; summary.Cell(row, 2).Value = "This period"; summary.Cell(row, 3).Value = "Previous period";
        summary.Range(row, 1, row, 3).Style.Font.SetBold();
        row++;
        var s = r.Summary;
        var p = r.Previous;
        var measures = new (string, object?, object?)[]
        {
            ("Machines worked", $"{s.MachinesWorked} of {s.MachineCount}", $"{p.MachinesWorked} of {p.MachineCount}"),
            ("Uptime %", s.UptimePercent, p.UptimePercent),
            ("Running hours", Math.Round(s.RunningHours, 1), Math.Round(p.RunningHours, 1)),
            ("Stopped hours", Math.Round(s.StoppedHours, 1), Math.Round(p.StoppedHours, 1)),
            ("Stops", s.Stops, p.Stops),
            ("Starts", s.Starts, p.Starts),
            ("Avg run between stops (min)", s.MtbfMinutes, p.MtbfMinutes),
            ("Avg time to restart (min)", s.MttrMinutes, p.MttrMinutes),
            ("Short stops (<5 min)", s.ShortStops, p.ShortStops),
            ("Monitored %", s.MonitoredPercent, p.MonitoredPercent),
            ("Dropouts", s.Dropouts, p.Dropouts),
        };
        foreach (var (k, now, before) in measures)
        {
            summary.Cell(row, 1).Value = k;
            summary.Cell(row, 2).Value = XLCellValue.FromObject(now);
            summary.Cell(row++, 3).Value = XLCellValue.FromObject(before);
        }

        row++;
        summary.Cell(row, 1).Value = "Stop length"; summary.Cell(row, 2).Value = "Stops"; summary.Cell(row, 3).Value = "Stopped minutes";
        summary.Range(row, 1, row, 3).Style.Font.SetBold();
        row++;
        foreach (var b in r.StopProfile)
        {
            summary.Cell(row, 1).Value = BandLabels.GetValueOrDefault(b.Key, b.Key);
            summary.Cell(row, 2).Value = b.Count;
            summary.Cell(row++, 3).Value = b.Minutes;
        }

        row++;
        summary.Cell(row++, 1).Value = $"Generated by {header.GeneratedBy}, {DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", Inv)} UTC";
        summary.Cell(row, 1).Value = header.ProductCredit;
        summary.Cell(row, 1).Style.Font.SetItalic().Font.SetFontColor(XLColor.Gray);
        summary.Columns().AdjustToContents();

        Table(wb, "Machines", "MachineScorecard", MachineColumns, r.Machines.Select(MachineRow));
        Table(wb, "Daily", "MachineDays", DayColumns, DayRows(r, tz));
        Table(wb, "Stops", "StopLog", new[] { "Machine", "Layouts", "Stopped At", "Restarted At", "Minutes", "Still Stopped" },
            r.AllStops.Select(x => new object?[]
            {
                x.DisplayName, string.Join(", ", r.Machines.FirstOrDefault(m => m.MachineId == x.MachineId)?.Layouts ?? []),
                (x.StartedBefore ? "Before " : "") + Local(x.StartUtc, tz, "yyyy-MM-dd HH:mm:ss"), x.Ongoing ? "" : Local(x.EndUtc, tz, "yyyy-MM-dd HH:mm:ss"), x.Minutes, x.Ongoing ? "Yes" : "",
            }));
        if (r.Layouts.Count > 0)
            Table(wb, "Layouts", "LayoutFigures", new[] { "Layout", "Machines", "Running Hours", "Stopped Hours", "Uptime %", "Stops", "Avg Run Between Stops (min)", "Avg Time to Restart (min)" },
                r.Layouts.Select(l => new object?[] { l.Name, l.MachineCount, Math.Round(l.RunningHours, 2), Math.Round(l.StoppedHours, 2), l.UptimePercent, l.Stops, l.MtbfMinutes, l.MttrMinutes }));

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Table(XLWorkbook wb, string sheetName, string tableName, string[] columns, IEnumerable<object?[]> rows)
    {
        var sheet = wb.Worksheets.Add(sheetName);
        for (var c = 0; c < columns.Length; c++) sheet.Cell(1, c + 1).Value = columns[c];
        var r = 2;
        foreach (var values in rows)
        {
            for (var c = 0; c < values.Length; c++) sheet.Cell(r, c + 1).Value = XLCellValue.FromObject(values[c]);
            r++;
        }
        // A table needs a data row; an empty selection gets one blank row.
        var table = sheet.Range(1, 1, Math.Max(2, r - 1), columns.Length).CreateTable(tableName);
        table.Theme = XLTableTheme.TableStyleLight9;
        sheet.SheetView.FreezeRows(1);
        sheet.Columns().AdjustToContents();
    }

    /// <summary>One row per machine per day: the shape that pivots best.</summary>
    public static byte[] ToCsv(PeriodReport r, TimeZoneInfo tz)
    {
        static string Esc(object? v)
        {
            var s = v switch { null => "", double d => d.ToString("0.##", Inv), IFormattable f => f.ToString(null, Inv), _ => v.ToString() ?? "" };
            // Neutralise spreadsheet formula injection from user-entered names.
            if (s.Length > 0 && "=+-@".Contains(s[0]) && v is string) s = "'" + s;
            return s.Contains('"') || s.Contains(',') || s.Contains('\n') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        }

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', DayColumns.Select(Esc)));
        foreach (var row in DayRows(r, tz)) sb.AppendLine(string.Join(',', row.Select(Esc)));
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }
}
