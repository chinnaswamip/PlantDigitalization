using ClosedXML.Excel;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.MachineMonitoring.Access;
using PlantDigitalization.Modules.Production.Jobs;
using PlantDigitalization.Modules.Production.Oee;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Branding;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Organisation;
using PlantDigitalization.Platform.Security;
using static PlantDigitalization.Api.Endpoints.ProductionEndpoints;

namespace PlantDigitalization.Api.Endpoints;

/// <summary>Job entry on the floor (operator sign-on, rejections), the operator-wise report and component cycle times.</summary>
public static class JobEndpoints
{
    public sealed record SignOnInput(Guid MachineId);
    public sealed record CycleInput(Guid MachineId, string Material, string? Description, double CycleSeconds);
    public sealed record DefaultCycleInput(double CycleSeconds);

    private static IResult Invalid(string field, string message) => Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    public static void MapJobEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/production/plants/{plantId:guid}");

        g.MapGet("/jobs/today", async (Guid plantId, HttpContext http, PlatformDbContext platform, MachineAccessService access, JobService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access);
            return s.Error ?? Results.Ok(await svc.TodayAsync(s.Plant!, s.Machines!, http.User.GetUserId(), http.RequestAborted));
        }).RequirePermission(Permissions.ProductionView);

        g.MapPost("/jobs/sign-on", async (Guid plantId, SignOnInput input, HttpContext http, PlatformDbContext platform, MachineAccessService access,
            JobService svc, AuditService audit) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.RejectsEnter, platform, access);
            if (s.Error is not null) return s.Error;
            var machine = s.Machines!.FirstOrDefault(m => m.Id == input.MachineId);
            if (machine is null) return Results.NotFound();
            try
            {
                var row = await svc.SignOnAsync(s.Plant!, machine, http.User.GetUserId(), http.User.GetDisplayName(), http.RequestAborted);
                await audit.WriteAsync(http.Audit(), "production.operator-signed-on", "machine", machine.Id.ToString(), plantId, new { row.ShiftDate, row.ShiftCode });
                return Results.Ok(new { row.OperatorName, row.SignedOnUtc });
            }
            catch (InvalidOperationException ex) { return Invalid("machineId", ex.Message); }
        }).RequirePermission(Permissions.RejectsEnter);

        g.MapPost("/jobs/start", async (Guid plantId, StartJobInput input, HttpContext http, PlatformDbContext platform, MachineAccessService access,
            JobService svc, AuditService audit) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.RejectsEnter, platform, access);
            if (s.Error is not null) return s.Error;
            var machine = s.Machines!.FirstOrDefault(m => m.Id == input.MachineId);
            if (machine is null) return Results.NotFound();
            var outcome = await svc.StartJobAsync(s.Plant!, machine, input, http.RequestAborted);
            if (outcome.Job is not { } job) return Invalid("material", outcome.Error ?? "Not valid.");
            await audit.WriteAsync(http.Audit(), "production.job-started", "machine", machine.Id.ToString(), plantId,
                new { job.OrderNumber, job.Material, job.StandardCycleSeconds, job.PlannedQuantity });
            return Results.Ok(new { job.OrderNumber, job.Material, job.StandardCycleSeconds });
        }).RequirePermission(Permissions.RejectsEnter);

        g.MapPost("/rejections", async (Guid plantId, RejectionInput input, HttpContext http, PlatformDbContext platform, MachineAccessService access,
            JobService svc, AuditService audit) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.RejectsEnter, platform, access);
            if (s.Error is not null) return s.Error;
            var machine = s.Machines!.FirstOrDefault(m => m.Id == input.MachineId);
            if (machine is null) return Results.NotFound();
            var outcome = await svc.RejectAsync(s.Plant!, machine, input, http.User.GetUserId(), http.User.GetDisplayName(), http.RequestAborted);
            if (outcome.Entry is not { } e) return Invalid("quantity", outcome.Error ?? "Not valid.");
            await audit.WriteAsync(http.Audit(), "production.rejection-recorded", "machine", machine.Id.ToString(), plantId,
                new { e.Id, e.OrderNumber, e.Quantity, e.ReasonCode, e.Disposition, e.ShiftDate, e.ShiftCode });
            return Results.Ok(new { e.Id, e.Quantity, e.AttributedUtc });
        }).RequirePermission(Permissions.RejectsEnter);

        g.MapDelete("/rejections/{id:long}", async (Guid plantId, long id, HttpContext http, PlatformDbContext platform, MachineAccessService access,
            JobService svc, AuditService audit, TimeProvider clock) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.RejectsEnter, platform, access);
            if (s.Error is not null) return s.Error;
            var e = await svc.FindAsync(plantId, id, http.RequestAborted);
            if (e is null || s.Machines!.All(m => m.Id != e.MachineId)) return Results.NotFound();
            var profile = await http.ProfileAsync();
            var own = e.EnteredBy == http.User.GetUserId() && clock.GetUtcNow().UtcDateTime - e.EnteredUtc < TimeSpan.FromHours(12);
            if (!own && profile.RequirePlant(Permissions.OrdersManage, plantId) is not null)
                return Results.Problem(statusCode: 403, title: "Only the person who entered it (within 12 hours) or a supervisor can remove it.");
            await svc.DeleteAsync(e, http.RequestAborted);
            await audit.WriteAsync(http.Audit(), "production.rejection-removed", "machine", e.MachineId.ToString(), plantId,
                new { e.Id, e.OrderNumber, e.Quantity, e.ReasonCode, e.EnteredByName });
            return Results.NoContent();
        }).RequirePermission(Permissions.RejectsEnter);

        g.MapGet("/operators/report", async (Guid plantId, DateOnly? from, DateOnly? to, string? shift, Guid[]? machineIds, HttpContext http,
            PlatformDbContext platform, MachineAccessService access, JobService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access, machineIds);
            if (s.Error is not null) return s.Error;
            var (f, t, err) = Period(s.Plant!, from, to);
            return err ?? Results.Ok(await svc.ReportAsync(s.Plant!, s.Machines!, f, t, string.IsNullOrEmpty(shift) ? null : shift, http.RequestAborted));
        }).RequirePermission(Permissions.ProductionView);

        g.MapGet("/operators/export", async (Guid plantId, DateOnly? from, DateOnly? to, string? shift, Guid[]? machineIds, HttpContext http,
            PlatformDbContext platform, MachineAccessService access, JobService svc, AuditService audit, IOptions<BrandingOptions> branding) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access, machineIds);
            if (s.Error is not null) return s.Error;
            var (f, t, err) = Period(s.Plant!, from, to);
            if (err is not null) return err;
            var sh = string.IsNullOrEmpty(shift) ? null : shift;
            var report = await svc.ReportAsync(s.Plant!, s.Machines!, f, t, sh, http.RequestAborted);
            var span = f == t ? $"{f:yyyy-MM-dd}" : $"{f:yyyy-MM-dd}_to_{t:yyyy-MM-dd}";
            await audit.WriteAsync(http.Audit(), "production.report-exported", "report", $"operators:{span}", plantId, new { from = f, to = t, shift = sh });
            return Results.File(Excel(report, s.Plant!, branding.Value, http.User.GetUserName()),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"operator-report-{s.Plant!.Code}-{span}.xlsx");
        }).RequirePermission(Permissions.ProductionView);

        // ---- component cycle times (they set the target)
        g.MapGet("/cycle-times", async (Guid plantId, HttpContext http, PlatformDbContext platform, MachineAccessService access, JobService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.MachinesManage, platform, access);
            return s.Error ?? Results.Ok(await svc.CycleTimesAsync(plantId, s.Machines!, http.RequestAborted));
        }).RequirePermission(Permissions.MachinesManage);

        g.MapPut("/cycle-times", async (Guid plantId, CycleInput input, HttpContext http, PlatformDbContext platform, MachineAccessService access,
            JobService svc, AuditService audit) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.MachinesManage, platform, access);
            if (s.Error is not null) return s.Error;
            if (s.Machines!.All(m => m.Id != input.MachineId)) return Results.NotFound();
            var material = input.Material?.Trim() ?? "";
            if (material.Length is 0 or > 40) return Invalid("material", "Enter the component (material) number.");
            if (input.CycleSeconds is <= 0 or > 86400) return Invalid("cycleSeconds", "Enter a cycle time in seconds, more than 0.");
            var row = await svc.SetCycleAsync(input.MachineId, material, input.Description, input.CycleSeconds, http.User.GetDisplayName(), http.RequestAborted);
            await audit.WriteAsync(http.Audit(), "production.cycle-time-set", "machine", input.MachineId.ToString(), plantId, new { row.Material, row.CycleSeconds });
            return Results.Ok(row);
        }).RequirePermission(Permissions.MachinesManage);

        g.MapDelete("/cycle-times/{machineId:guid}/{material}", async (Guid plantId, Guid machineId, string material, HttpContext http, PlatformDbContext platform,
            MachineAccessService access, JobService svc, AuditService audit) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.MachinesManage, platform, access);
            if (s.Error is not null) return s.Error;
            if (s.Machines!.All(m => m.Id != machineId) || !await svc.RemoveCycleAsync(machineId, material, http.RequestAborted)) return Results.NotFound();
            await audit.WriteAsync(http.Audit(), "production.cycle-time-removed", "machine", machineId.ToString(), plantId, new { material });
            return Results.NoContent();
        }).RequirePermission(Permissions.MachinesManage);

        g.MapPut("/cycle-times/{machineId:guid}/default", async (Guid plantId, Guid machineId, DefaultCycleInput input, HttpContext http, PlatformDbContext platform,
            MachineAccessService access, JobService svc, AuditService audit) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.MachinesManage, platform, access);
            if (s.Error is not null) return s.Error;
            if (input.CycleSeconds is <= 0 or > 86400) return Invalid("cycleSeconds", "Enter a cycle time in seconds, more than 0.");
            if (s.Machines!.All(m => m.Id != machineId) || !await svc.SetDefaultCycleAsync(machineId, input.CycleSeconds, http.RequestAborted)) return Results.NotFound();
            await audit.WriteAsync(http.Audit(), "production.default-cycle-set", "machine", machineId.ToString(), plantId, new { input.CycleSeconds });
            return Results.NoContent();
        }).RequirePermission(Permissions.MachinesManage);
    }

    private static string Pct(double? v) => v is { } x ? $"{x * 100:0.0}%" : "—";

    private static byte[] Excel(OperatorReportResponse r, Plant plant, BrandingOptions b, string user)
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
        void Put(IXLWorksheet ws, int row, object?[] v) { for (var i = 0; i < v.Length; i++) ws.Cell(row, i + 1).Value = XLCellValue.FromObject(v[i] ?? ""); }
        object?[] Fig(OeeFigures f) => [Math.Round(f.PlannedMinutes / 60, 1), Math.Round(f.RunMinutes / 60, 1), f.Good, f.Reject,
            f.Total > 0 ? $"{(double)f.Reject / f.Total * 100:0.0}%" : "—", Math.Round(f.TargetParts), f.TargetParts > 0 ? $"{f.Good / f.TargetParts * 100:0.0}%" : "—",
            Pct(f.Availability), Pct(f.Performance), Pct(f.Quality), Pct(f.Oee), Math.Round(f.DowntimeMinutes / 60, 1)];
        string[] figCols = ["Planned h", "Run h", "Good", "Rejected", "Reject %", "Target", "Good vs target", "Availability", "Performance", "Quality", "OEE", "Downtime h"];

        var ws1 = wb.Worksheets.Add("By operator");
        Header(ws1, "Operator-wise performance", ["Operator", "Shifts", "Machines", .. figCols, "Stops without reason"]);
        var row = 5;
        foreach (var o in r.Operators) Put(ws1, row++, [o.Operator, o.Shifts, string.Join(", ", o.Machines), .. Fig(o.Figures), o.Untagged]);
        ws1.Columns().AdjustToContents();

        var ws2 = wb.Worksheets.Add("By operator, machine, shift");
        Header(ws2, "Operator on each machine and shift", ["Date", "Shift", "Machine", "Operator", "From", "To", "Jobs", .. figCols, "Stops without reason"]);
        row = 5;
        foreach (var w in r.Windows.OrderBy(w => w.FromUtc).ThenBy(w => w.MachineName))
            Put(ws2, row++, [w.ShiftDate.ToString("dd MMM yyyy"), w.ShiftCode, w.MachineName, w.Operator,
                TimeZoneInfo.ConvertTimeFromUtc(w.FromUtc, tz).ToString("HH:mm"), TimeZoneInfo.ConvertTimeFromUtc(w.ToUtc, tz).ToString("HH:mm"),
                string.Join(", ", w.Orders), .. Fig(w.Figures), w.Untagged]);
        ws2.Columns().AdjustToContents();

        var ws3 = wb.Worksheets.Add("Rejections");
        Header(ws3, "Rejections entered", ["Entered", "Machine", "Shift date", "Shift", "Job", "Component", "Quantity", "Reason", "Category", "Disposition", "Remarks", "Entered by"]);
        row = 5;
        foreach (var x in r.Rejections.OrderBy(x => x.EnteredUtc))
            Put(ws3, row++, [TimeZoneInfo.ConvertTimeFromUtc(x.EnteredUtc, tz).ToString("dd MMM HH:mm"), x.MachineName, x.ShiftDate.ToString("dd MMM yyyy"), x.ShiftCode,
                x.OrderNumber, x.Material, x.Quantity, x.ReasonName, x.Category, x.Disposition, x.Remarks, x.EnteredBy]);
        ws3.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
