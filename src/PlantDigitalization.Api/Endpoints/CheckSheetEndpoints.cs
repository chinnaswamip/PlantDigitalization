using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.MachineMonitoring.Access;
using PlantDigitalization.Modules.Production.CheckSheets;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Branding;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Organisation;
using PlantDigitalization.Platform.Security;
using static PlantDigitalization.Api.Endpoints.ProductionEndpoints;

namespace PlantDigitalization.Api.Endpoints;

public static class CheckSheetEndpoints
{
    public static void MapCheckSheetEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/production/plants/{plantId:guid}/checks");

        g.MapGet("/today", async (Guid plantId, HttpContext http, PlatformDbContext platform, MachineAccessService access, CheckSheetService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access);
            return s.Error ?? Results.Ok(await svc.TodayAsync(s.Plant!, s.Machines!, http.RequestAborted));
        }).RequirePermission(Permissions.ProductionView);

        g.MapGet("/templates", async (Guid plantId, HttpContext http, CheckSheetService svc) =>
        {
            var profile = await http.ProfileAsync();
            if (profile.RequirePlant(Permissions.ProductionView, plantId) is { } denied) return denied;
            return Results.Ok((await svc.TemplatesAsync(plantId, http.RequestAborted)).Select(CheckSheetService.Dto));
        }).RequirePermission(Permissions.ProductionView);

        g.MapPost("/entries", async (Guid plantId, CheckEntryInput input, HttpContext http, PlatformDbContext platform, MachineAccessService access,
            CheckSheetService svc, AuditService audit) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ChecksFill, platform, access);
            if (s.Error is not null) return s.Error;
            var machine = s.Machines!.FirstOrDefault(m => m.Id == input.MachineId);
            if (machine is null) return Results.NotFound();
            var outcome = await svc.SubmitAsync(s.Plant!, machine, input, http.User.GetUserId(), http.User.GetDisplayName(), http.RequestAborted);
            if (outcome.Entry is not { } e)
                return outcome.Conflict ? Results.Problem(statusCode: 409, title: outcome.Error)
                    : Results.ValidationProblem(new Dictionary<string, string[]> { ["results"] = [outcome.Error ?? "Not valid."] });
            await audit.WriteAsync(http.Audit(), "production.check-recorded", "machine", machine.Id.ToString(), plantId,
                new { entryId = e.Id, e.TemplateId, e.SlotKey, e.FailedItems });
            return Results.Ok(new { e.Id, e.SubmittedUtc, e.FailedItems, Late = e.SubmittedUtc > e.DueUtc });
        }).RequirePermission(Permissions.ChecksFill);

        g.MapGet("/entries/{id:long}", async (Guid plantId, long id, HttpContext http, PlatformDbContext platform, MachineAccessService access, CheckSheetService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access);
            if (s.Error is not null) return s.Error;
            var e = await svc.EntryAsync(plantId, id, s.Machines!, http.RequestAborted);
            return e is null ? Results.NotFound() : Results.Ok(e);
        }).RequirePermission(Permissions.ProductionView);

        g.MapGet("/report", async (Guid plantId, DateOnly? from, DateOnly? to, string? shift, Guid? templateId, Guid[]? machineIds, HttpContext http,
            PlatformDbContext platform, MachineAccessService access, CheckSheetService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access, machineIds);
            if (s.Error is not null) return s.Error;
            var (f, t, err) = Period(s.Plant!, from, to);
            return err ?? Results.Ok(await svc.ReportAsync(s.Plant!, s.Machines!, f, t, string.IsNullOrEmpty(shift) ? null : shift, templateId, http.RequestAborted));
        }).RequirePermission(Permissions.ProductionView);

        g.MapGet("/trend", async (Guid plantId, Guid itemId, DateOnly? from, DateOnly? to, Guid[]? machineIds, HttpContext http,
            PlatformDbContext platform, MachineAccessService access, CheckSheetService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access, machineIds);
            if (s.Error is not null) return s.Error;
            var (f, t, err) = Period(s.Plant!, from, to);
            if (err is not null) return err;
            var trend = await svc.TrendAsync(s.Plant!, s.Machines!, itemId, f, t, http.RequestAborted);
            return trend is null ? Results.NotFound() : Results.Ok(trend);
        }).RequirePermission(Permissions.ProductionView);

        g.MapGet("/export", async (Guid plantId, DateOnly? from, DateOnly? to, string? shift, Guid? templateId, Guid[]? machineIds, HttpContext http,
            PlatformDbContext platform, MachineAccessService access, CheckSheetService svc, ProductionDbContext db, AuditService audit, IOptions<BrandingOptions> branding) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access, machineIds);
            if (s.Error is not null) return s.Error;
            var (f, t, err) = Period(s.Plant!, from, to);
            if (err is not null) return err;
            var sh = string.IsNullOrEmpty(shift) ? null : shift;
            var report = await svc.ReportAsync(s.Plant!, s.Machines!, f, t, sh, templateId, http.RequestAborted);
            var entryIds = report.Log.Where(r => r.EntryId.HasValue).Select(r => r.EntryId!.Value).ToList();
            var results = await db.CheckResults.AsNoTracking().Where(r => entryIds.Contains(r.EntryId)).ToListAsync(http.RequestAborted);
            var span = f == t ? $"{f:yyyy-MM-dd}" : $"{f:yyyy-MM-dd}_to_{t:yyyy-MM-dd}";
            await audit.WriteAsync(http.Audit(), "production.report-exported", "report", $"checks:{span}", plantId, new { from = f, to = t, shift = sh, templateId });
            var bytes = Excel(report, results, s.Plant!, branding.Value, http.User.GetUserName());
            return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"check-sheets-{s.Plant!.Code}-{span}.xlsx");
        }).RequirePermission(Permissions.ProductionView);
    }

    private static string Pct(double? v) => v is { } x ? $"{x * 100:0.0}%" : "—";

    private static byte[] Excel(CheckReportResponse r, List<CheckResult> results, Plant plant, BrandingOptions b, string user)
    {
        var tz = plant.ResolveTimeZone();
        using var wb = new XLWorkbook();

        void Header(IXLWorksheet ws, string title, string[] columns)
        {
            ws.Cell(1, 1).Value = $"{b.Customer.Name} · {plant.Name}";
            ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(13);
            ws.Cell(2, 1).Value = $"{title} · {r.From:dd MMM yyyy} – {r.To:dd MMM yyyy}{(r.Shift is null ? "" : $" · Shift {r.Shift}")} · exported by {user}";
            ws.Cell(2, 1).Style.Font.SetFontColor(XLColor.Gray);
            for (var i = 0; i < columns.Length; i++)
            {
                var c = ws.Cell(4, i + 1);
                c.Value = columns[i];
                c.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(XLColor.FromHtml("#1F4E79"));
            }
        }

        void Put(IXLWorksheet ws, int row, object?[] v)
        {
            for (var i = 0; i < v.Length; i++) ws.Cell(row, i + 1).Value = XLCellValue.FromObject(v[i] ?? "");
        }

        string[] statCols = ["", "Checks due", "On time", "Late", "Missed", "Failed", "On time %", "Completed %"];
        object?[] Stat(CheckStatRow x) => [x.Label, x.Expected, x.OnTime, x.Late, x.Missed, x.Failed, Pct(x.Compliance), Pct(x.Completion)];

        var ws1 = wb.Worksheets.Add("Compliance");
        Header(ws1, "Check sheet compliance", ["Machine", .. statCols[1..]]);
        var row = 5;
        foreach (var m in r.Machines) Put(ws1, row++, Stat(m));
        Put(ws1, row, Stat(r.Summary with { Label = "All machines" }));
        ws1.Row(row).Style.Font.SetBold();
        row += 2;
        foreach (var x in r.Templates) Put(ws1, row++, Stat(x));
        ws1.Columns().AdjustToContents();

        var ws2 = wb.Worksheets.Add("Check log");
        Header(ws2, "Check log", ["Machine", "Check sheet", "Shift date", "Shift", "Check", "Due by", "Filled in", "By", "Status", "Items failed", "Remarks"]);
        row = 5;
        foreach (var x in r.Log.OrderBy(x => x.DueUtc).ThenBy(x => x.MachineName))
            Put(ws2, row++, [x.MachineName, x.TemplateName, x.ShiftDate.ToString("dd MMM yyyy"), x.ShiftCode, x.Index == 0 ? "Start of shift" : $"#{x.Index}",
                TimeZoneInfo.ConvertTimeFromUtc(x.DueUtc, tz).ToString("dd MMM HH:mm"),
                x.SubmittedUtc is { } su ? TimeZoneInfo.ConvertTimeFromUtc(su, tz).ToString("dd MMM HH:mm") : "",
                x.SubmittedBy, x.Status switch { SlotStatuses.Done => "On time", SlotStatuses.Late => "Late", SlotStatuses.Overdue => "Overdue", _ => "Missed" },
                x.EntryId.HasValue ? x.FailedItems : "", x.Remarks]);
        ws2.Columns().AdjustToContents();

        var items = r.AllTemplates.SelectMany(t => t.Items.Select(i => (i, t))).ToDictionary(x => x.i.Id);
        var log = r.Log.Where(x => x.EntryId.HasValue).ToDictionary(x => x.EntryId!.Value);
        var ws3 = wb.Worksheets.Add("Results");
        Header(ws3, "Every recorded value", ["Machine", "Check sheet", "Filled in", "Item", "Method", "Value", "Unit", "Lower limit", "Upper limit", "Result"]);
        row = 5;
        foreach (var x in results.Where(x => items.ContainsKey(x.ItemId) && log.ContainsKey(x.EntryId)).OrderBy(x => log[x.EntryId].SubmittedUtc).ThenBy(x => items[x.ItemId].i.Text))
        {
            var (i, t) = items[x.ItemId];
            var e = log[x.EntryId];
            Put(ws3, row++, [e.MachineName, t.Name, TimeZoneInfo.ConvertTimeFromUtc(e.SubmittedUtc!.Value, tz).ToString("dd MMM HH:mm"), i.Text, i.Method,
                x.Value.HasValue ? x.Value.Value : "", i.Unit, i.Lower.HasValue ? i.Lower.Value : "", i.Upper.HasValue ? i.Upper.Value : "", x.Ok ? "OK" : "NOT OK"]);
        }
        ws3.Columns().AdjustToContents();

        var ws4 = wb.Worksheets.Add("Measurements");
        Header(ws4, "Measurement capability", ["Item", "Check sheet", "Unit", "Nominal", "Lower", "Upper", "Readings", "Mean", "Min", "Max", "Std dev", "Cpk", "Out of limits"]);
        row = 5;
        foreach (var x in r.Measurements)
            Put(ws4, row++, [x.Text, x.TemplateName, x.Unit, x.Nominal, x.Lower, x.Upper, x.N, x.Mean, x.Min, x.Max, x.StdDev, x.Cpk, x.OutOfLimits]);
        ws4.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
