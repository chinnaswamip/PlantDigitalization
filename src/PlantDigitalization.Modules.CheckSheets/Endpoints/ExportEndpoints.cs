using System.ComponentModel.DataAnnotations;
using System.Globalization;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using PlantDigitalization.Modules.CheckSheets.Services;
using PlantDigitalization.Platform.Contracts;
using P = PlantDigitalization.Modules.CheckSheets.CheckSheetPermissions;

namespace PlantDigitalization.Modules.CheckSheets.Endpoints;

public sealed record ExportSheetInput(
    [property: Required, StringLength(31)] string Name,
    [property: Required, MaxLength(50_000)] IReadOnlyList<IReadOnlyList<string>> Rows);

public sealed record ExportInput(
    [property: Required, RegularExpression(@"^[\w\-]{1,60}$")] string FileName,
    [property: Required, MinLength(1), MaxLength(20)] IReadOnlyList<ExportSheetInput> Sheets);

/// <summary>
/// Excel export of what a page shows (the page sends its tables as rows of text). Built on the server with ClosedXML,
/// so the browser loads no spreadsheet library. Text that Excel could run as a formula is stored as quote-prefixed text.
/// </summary>
public static class ExportEndpoints
{
    private const int MaxCols = 120, MaxCell = 2000, MaxCells = 1_500_000;

    public static void Map(RouteGroupBuilder g)
    {
        g.MapPost("/export/xlsx", async (Guid plantId, ExportInput input, CheckSheetContext ctx, IAuditWriter audit, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Export)) return Results.Problem(statusCode: 403, title: "You cannot export in this plant.");
            if (input.Sheets.Sum(s => s.Rows.Sum(r => (long)r.Count)) > MaxCells || input.Sheets.Any(s => s.Rows.Any(r => r.Count > MaxCols)))
                return ModuleResults.Invalid("sheets", "Too much data for one export. Narrow the date range or filters.");

            using var wb = new XLWorkbook();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (s, i) in input.Sheets.Select((s, i) => (s, i)))
            {
                var name = new string(s.Name.Where(c => !@"\/?*[]:".Contains(c)).ToArray()).Trim();
                if (name.Length == 0) name = "Sheet" + (i + 1);
                if (name.Length > 28) name = name[..28];
                while (!used.Add(name)) name = (name.Length > 25 ? name[..25] : name) + "_" + i;
                var ws = wb.Worksheets.Add(name);
                for (var r = 0; r < s.Rows.Count; r++)
                    for (var c = 0; c < s.Rows[r].Count; c++)
                    {
                        var v = s.Rows[r][c] ?? "";
                        if (v.Length > MaxCell) v = v[..MaxCell];
                        var cell = ws.Cell(r + 1, c + 1);
                        if (r > 0 && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var num) && v.Trim() == v && !v.StartsWith('+'))
                            cell.Value = num;
                        else
                        {
                            // text, never a formula: risky leading characters get Excel's quote prefix
                            cell.Value = v;
                            if (Risky(v)) cell.Style.IncludeQuotePrefix = true;
                        }
                    }
                if (s.Rows.Count > 0) ws.Row(1).Style.Font.Bold = true;
                ws.Columns().AdjustToContents(1, Math.Min(s.Rows.Count, 300), 6, 60);
                ws.SheetView.FreezeRows(1);
            }
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.export", "export", input.FileName, plantId,
                new { input.FileName, sheets = input.Sheets.Select(s => new { s.Name, rows = s.Rows.Count }) }, http.RequestAborted);
            return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", input.FileName + ".xlsx");
        }).RequirePermission(P.Export);
    }

    /// <summary>Text starting with = + - @ (or tab / CR) could act as a formula in a spreadsheet.</summary>
    internal static bool Risky(string v) => v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or (char)9 or (char)13;
}
