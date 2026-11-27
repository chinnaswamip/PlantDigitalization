using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.MachineMonitoring.Access;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.Production;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Oee;
using PlantDigitalization.Modules.Production.Sap;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Branding;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Organisation;
using PlantDigitalization.Platform.Security;

namespace PlantDigitalization.Api.Endpoints;

public static class ProductionEndpoints
{
    public sealed record TagInput(Guid MachineId, DateTime StopStartUtc, string ReasonCode, string? Comment);
    public sealed record OrderAction(Guid? MachineId);

    internal sealed record Scope(IResult? Error, Plant? Plant = null, List<Machine>? Machines = null);

    /// <summary>The plant and the machines this user may see in it for the permission, narrowed to the requested ones.</summary>
    internal static async Task<Scope> ScopeAsync(HttpContext http, Guid plantId, string permission, PlatformDbContext platform, MachineAccessService access, Guid[]? machineIds = null)
    {
        var profile = await http.ProfileAsync();
        if (profile.RequirePlant(permission, plantId) is { } denied) return new(denied);
        var plant = await platform.Plants.AsNoTracking().FirstOrDefaultAsync(p => p.Id == plantId);
        if (plant is null) return new(Results.NotFound());
        var machines = await access.VisibleMachinesAsync(profile, permission, plantId);
        if (machineIds is { Length: > 0 }) machines = machines.Where(m => machineIds.Contains(m.Id)).ToList();
        return new(null, plant, machines);
    }

    internal static (DateOnly From, DateOnly To, IResult? Error) Period(Plant plant, DateOnly? from, DateOnly? to)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, plant.ResolveTimeZone()));
        var f = from ?? today.AddDays(-6);
        var t = to ?? today;
        if (t > today) t = today;
        if (t < f) return (f, t, Results.ValidationProblem(new Dictionary<string, string[]> { ["to"] = ["The end date is before the start date."] }));
        if (t.DayNumber - f.DayNumber + 1 > ProductionService.MaxDays)
            return (f, t, Results.ValidationProblem(new Dictionary<string, string[]> { ["from"] = [$"Choose at most {ProductionService.MaxDays} days."] }));
        return (f, t, null);
    }

    public static void MapProductionEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/production/plants/{plantId:guid}");

        g.MapGet("/live", async (Guid plantId, Guid[]? machineIds, HttpContext http, PlatformDbContext platform, MachineAccessService access, ProductionService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access, machineIds);
            return s.Error ?? Results.Ok(await svc.LiveAsync(s.Plant!, s.Machines!, http.RequestAborted));
        }).RequirePermission(Permissions.ProductionView);

        g.MapGet("/machines/{machineId:guid}", async (Guid plantId, Guid machineId, HttpContext http, PlatformDbContext platform, MachineAccessService access, ProductionService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access);
            if (s.Error is not null) return s.Error;
            var machine = s.Machines!.FirstOrDefault(m => m.Id == machineId);
            return machine is null ? Results.NotFound() : Results.Ok(await svc.MachineAsync(s.Plant!, machine, http.RequestAborted));
        }).RequirePermission(Permissions.ProductionView);

        g.MapGet("/oee", async (Guid plantId, DateOnly? from, DateOnly? to, string? shift, Guid[]? machineIds, HttpContext http,
            PlatformDbContext platform, MachineAccessService access, ProductionService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access, machineIds);
            if (s.Error is not null) return s.Error;
            var (f, t, err) = Period(s.Plant!, from, to);
            return err ?? Results.Ok(await svc.OeeAsync(s.Plant!, s.Machines!, f, t, string.IsNullOrEmpty(shift) ? null : shift, http.RequestAborted));
        }).RequirePermission(Permissions.ProductionView);

        g.MapGet("/oee/export", async (Guid plantId, DateOnly? from, DateOnly? to, string? shift, Guid[]? machineIds, HttpContext http,
            PlatformDbContext platform, MachineAccessService access, ProductionService svc, AuditService audit, IOptions<BrandingOptions> branding) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access, machineIds);
            if (s.Error is not null) return s.Error;
            var (f, t, err) = Period(s.Plant!, from, to);
            if (err is not null) return err;
            var sh = string.IsNullOrEmpty(shift) ? null : shift;
            var oee = await svc.OeeAsync(s.Plant!, s.Machines!, f, t, sh, http.RequestAborted);
            var downtime = await svc.DowntimeAsync(s.Plant!, s.Machines!, f, t, sh, http.RequestAborted);
            var span = f == t ? $"{f:yyyy-MM-dd}" : $"{f:yyyy-MM-dd}_to_{t:yyyy-MM-dd}";
            await audit.WriteAsync(http.Audit(), "production.report-exported", "report", $"oee:{span}", plantId, new { from = f, to = t, shift = sh });
            var bytes = OeeExcel(oee, downtime, s.Plant!, branding.Value, http.User.GetUserName());
            return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"oee-report-{s.Plant!.Code}-{span}.xlsx");
        }).RequirePermission(Permissions.ProductionView);

        g.MapGet("/downtime", async (Guid plantId, DateOnly? from, DateOnly? to, string? shift, Guid[]? machineIds, HttpContext http,
            PlatformDbContext platform, MachineAccessService access, ProductionService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access, machineIds);
            if (s.Error is not null) return s.Error;
            var (f, t, err) = Period(s.Plant!, from, to);
            return err ?? Results.Ok(await svc.DowntimeAsync(s.Plant!, s.Machines!, f, t, string.IsNullOrEmpty(shift) ? null : shift, http.RequestAborted));
        }).RequirePermission(Permissions.ProductionView);

        g.MapPost("/downtime", async (Guid plantId, TagInput input, HttpContext http, PlatformDbContext platform, MachineAccessService access,
            ProductionService svc, AuditService audit) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.DowntimeEdit, platform, access);
            if (s.Error is not null) return s.Error;
            if (s.Machines!.All(m => m.Id != input.MachineId)) return Results.NotFound();
            var entry = await svc.TagAsync(input.MachineId, input.StopStartUtc, input.ReasonCode, input.Comment, http.User.GetUserId(), http.User.GetUserName(), http.RequestAborted);
            if (entry is null) return Results.ValidationProblem(new Dictionary<string, string[]> { ["reasonCode"] = ["Unknown reason."] });
            await audit.WriteAsync(http.Audit(), "production.downtime-reason", "machine", input.MachineId.ToString(), plantId,
                new { stopStartUtc = entry.StopStartUtc, entry.ReasonCode, entry.Comment });
            return Results.Ok(new { entry.MachineId, entry.StopStartUtc, entry.ReasonCode, entry.Comment, entry.EnteredByName });
        }).RequirePermission(Permissions.DowntimeEdit);

        g.MapGet("/reference", async (Guid plantId, HttpContext http, ProductionService svc) =>
        {
            var profile = await http.ProfileAsync();
            if (profile.RequirePlant(Permissions.ProductionView, plantId) is { } denied) return denied;
            var shifts = await svc.ShiftsAsync(plantId, http.RequestAborted);
            var reasons = await svc.ReasonsAsync(http.RequestAborted);
            return Results.Ok(new
            {
                Shifts = shifts.Select(s => new { s.Code, s.Name, s.StartMinute, s.DurationMinutes, s.BreakOffsetMinutes, s.BreakMinutes }),
                Reasons = reasons.Select(r => new { r.Code, r.Name, r.Category, r.IsPlanned, r.Color, r.LocalName }),
                ReasonThresholdMinutes = ProductionService.ReasonThresholdMinutes,
            });
        }).RequirePermission(Permissions.ProductionView);

        g.MapGet("/orders", async (Guid plantId, string? status, HttpContext http, PlatformDbContext platform, MachineAccessService access, ProductionService svc) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.ProductionView, platform, access);
            return s.Error ?? Results.Ok(await svc.OrdersAsync(plantId, s.Machines!, status, http.RequestAborted));
        }).RequirePermission(Permissions.ProductionView);

        g.MapPost("/orders/{orderNumber}/start", async (Guid plantId, string orderNumber, OrderAction input, HttpContext http,
            PlatformDbContext platform, MachineAccessService access, ProductionDbContext db, AuditService audit, TimeProvider clock) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.OrdersManage, platform, access);
            if (s.Error is not null) return s.Error;
            var order = await db.Orders.FirstOrDefaultAsync(o => o.OrderNumber == orderNumber && o.PlantId == plantId);
            if (order is null) return Results.NotFound();
            if (order.Status != OrderStatuses.Released) return Results.Problem(statusCode: 409, title: "Only a released order can be started.");
            var machineId = input.MachineId ?? order.MachineId;
            if (machineId is null || s.Machines!.All(m => m.Id != machineId)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["machineId"] = ["Choose a machine."] });
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var running in await db.Orders.Where(o => o.MachineId == machineId && o.Status == OrderStatuses.Running).ToListAsync())
            {
                running.Status = OrderStatuses.Completed;
                running.ActualEndUtc = now;
            }
            order.MachineId = machineId;
            order.Status = OrderStatuses.Running;
            order.ActualStartUtc = now;
            await db.SaveChangesAsync();
            await audit.WriteAsync(http.Audit(), "production.order-started", "order", orderNumber, plantId, new { machineId });
            return Results.NoContent();
        }).RequirePermission(Permissions.OrdersManage);

        g.MapPost("/orders/{orderNumber}/complete", async (Guid plantId, string orderNumber, HttpContext http, PlatformDbContext platform,
            MachineAccessService access, ProductionDbContext db, AuditService audit, TimeProvider clock) =>
        {
            var s = await ScopeAsync(http, plantId, Permissions.OrdersManage, platform, access);
            if (s.Error is not null) return s.Error;
            var order = await db.Orders.FirstOrDefaultAsync(o => o.OrderNumber == orderNumber && o.PlantId == plantId);
            if (order is null) return Results.NotFound();
            if (order.Status != OrderStatuses.Running) return Results.Problem(statusCode: 409, title: "Only a running order can be completed.");
            order.Status = OrderStatuses.Completed;
            order.ActualEndUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync();
            await audit.WriteAsync(http.Audit(), "production.order-completed", "order", orderNumber, plantId);
            return Results.NoContent();
        }).RequirePermission(Permissions.OrdersManage);

        // ---- SAP S/4HANA integration
        g.MapGet("/integration", async (Guid plantId, HttpContext http, ProductionDbContext db, IOptions<SapOptions> sap, MachineAccessService access) =>
        {
            var profile = await http.ProfileAsync();
            if (profile.RequirePlant(Permissions.IntegrationManage, plantId) is { } denied) return denied;
            var o = sap.Value;
            var runs = await db.IntegrationRuns.AsNoTracking().OrderByDescending(r => r.Id).Take(40).ToListAsync();
            var confirmations = await db.Confirmations.AsNoTracking().OrderByDescending(c => c.ToUtc).ThenByDescending(c => c.Id).Take(60).ToListAsync();
            var machines = (await access.VisibleMachinesAsync(profile, Permissions.IntegrationManage, plantId)).ToDictionary(m => m.Id, m => m.DisplayName);
            var stats = new
            {
                Orders = await db.Orders.CountAsync(x => x.PlantId == plantId),
                Released = await db.Orders.CountAsync(x => x.PlantId == plantId && x.Status == OrderStatuses.Released),
                Running = await db.Orders.CountAsync(x => x.PlantId == plantId && x.Status == OrderStatuses.Running),
                Posted = await db.Confirmations.CountAsync(c => c.Status == ConfirmationStatuses.Posted),
                Pending = await db.Confirmations.CountAsync(c => c.Status != ConfirmationStatuses.Posted),
                WorkCenters = await db.Profiles.CountAsync(p => p.WorkCenter != null),
            };
            return Results.Ok(new
            {
                Connection = new
                {
                    o.Enabled, o.SystemName, o.Plant, o.Client,
                    Host = !string.IsNullOrWhiteSpace(o.DisplayHost) ? o.DisplayHost : Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Authority}" : "",
                    o.User, o.OrderSyncMinutes, o.ConfirmationMinutes,
                    Apis = new[]
                    {
                        new { Name = "Production Order (read)", Path = SapClient.OrderService + "/A_ProductionOrder_2", Direction = "SAP → Plant" },
                        new { Name = "Production Order Confirmation (post)", Path = SapClient.ConfirmationService + "/ProdnOrdConf2", Direction = "Plant → SAP" },
                    },
                },
                Stats = stats,
                Runs = runs,
                Confirmations = confirmations.Select(c => new
                {
                    c.Id, c.OrderNumber, c.Operation, c.WorkCenter, MachineName = machines.GetValueOrDefault(c.MachineId), c.FromUtc, c.ToUtc,
                    c.Yield, c.Scrap, c.RunMinutes, c.DowntimeMinutes, c.FinalConfirmation, c.Status, c.SapReference, c.Message, c.Attempts, c.PostedUtc,
                }),
            });
        }).RequirePermission(Permissions.IntegrationManage);

        g.MapPost("/integration/pull", async (Guid plantId, HttpContext http, SapSyncService sync, AuditService audit) =>
        {
            var profile = await http.ProfileAsync();
            if (profile.RequirePlant(Permissions.IntegrationManage, plantId) is { } denied) return denied;
            var run = await sync.PullOrdersAsync(http.User.GetUserName(), http.RequestAborted);
            await audit.WriteAsync(http.Audit(), "production.sap-orders-pulled", "integration", run.Id.ToString(), plantId, new { run.Status, run.Items });
            return Results.Ok(run);
        }).RequirePermission(Permissions.IntegrationManage);

        g.MapPost("/integration/post", async (Guid plantId, HttpContext http, SapSyncService sync, AuditService audit) =>
        {
            var profile = await http.ProfileAsync();
            if (profile.RequirePlant(Permissions.IntegrationManage, plantId) is { } denied) return denied;
            var run = await sync.PostConfirmationsAsync(http.User.GetUserName(), http.RequestAborted);
            await audit.WriteAsync(http.Audit(), "production.sap-confirmations-posted", "integration", run.Id.ToString(), plantId, new { run.Status, run.Items });
            return Results.Ok(run);
        }).RequirePermission(Permissions.IntegrationManage);
    }

    private static string Pct(double? v) => v is { } x ? $"{x * 100:0.0}%" : "—";

    private static byte[] OeeExcel(OeeResponse oee, DowntimeResponse downtime, Plant plant, BrandingOptions b, string user)
    {
        var tz = plant.ResolveTimeZone();
        using var wb = new XLWorkbook();

        void Header(IXLWorksheet ws, string title, string[] columns)
        {
            ws.Cell(1, 1).Value = $"{b.Customer.Name} · {plant.Name}";
            ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(13);
            ws.Cell(2, 1).Value = $"{title} · {oee.From:dd MMM yyyy} – {oee.To:dd MMM yyyy}{(oee.Shift is null ? "" : $" · Shift {oee.Shift}")} · exported by {user}";
            ws.Cell(2, 1).Style.Font.SetFontColor(XLColor.Gray);
            for (var i = 0; i < columns.Length; i++)
            {
                var c = ws.Cell(4, i + 1);
                c.Value = columns[i];
                c.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(XLColor.FromHtml("#1F4E79"));
            }
        }

        void Row(IXLWorksheet ws, int r, string label, string kind, OeeFigures f)
        {
            object[] v = [label, kind, Pct(f.Oee), Pct(f.Availability), Pct(f.Performance), Pct(f.Quality),
                Math.Round(f.PlannedMinutes / 60, 1), Math.Round(f.RunMinutes / 60, 1), Math.Round(f.DowntimeMinutes / 60, 1),
                f.Good, f.Reject, Math.Round(f.TargetParts), f.TargetParts > 0 ? $"{f.Good / f.TargetParts * 100:0.0}%" : "—"];
            for (var i = 0; i < v.Length; i++) ws.Cell(r, i + 1).Value = XLCellValue.FromObject(v[i]);
        }

        string[] cols = ["Machine", "Type", "OEE", "Availability", "Performance", "Quality", "Planned h", "Run h", "Downtime h", "Good", "Reject", "Target", "Output vs target"];
        var ws1 = wb.Worksheets.Add("OEE by machine");
        Header(ws1, "OEE by machine", cols);
        var r1 = 5;
        foreach (var m in oee.Machines.OrderBy(m => m.Machine.MachineNumber)) Row(ws1, r1++, m.Machine.DisplayName, m.Machine.Kind == MachineKinds.Cnc ? "CNC" : "Conventional", m.Figures);
        Row(ws1, r1, "Plant total", "", oee.Summary);
        ws1.Row(r1).Style.Font.SetBold();
        ws1.Columns().AdjustToContents();

        var ws2 = wb.Worksheets.Add("OEE by day");
        Header(ws2, "OEE by day", ["Day", "", .. cols[2..]]);
        var r2 = 5;
        foreach (var d in oee.Days) Row(ws2, r2++, d.Label, "", d.Figures);
        ws2.Columns().AdjustToContents();

        var ws3 = wb.Worksheets.Add("Downtime by reason");
        Header(ws3, "Downtime by reason", ["Reason", "Category", "Planned", "Stops", "Minutes", "Hours"]);
        var r3 = 5;
        foreach (var x in downtime.Reasons)
        {
            object[] v = [x.Name, x.Category, x.IsPlanned ? "Yes" : "No", x.Count, x.Minutes, Math.Round(x.Minutes / 60, 2)];
            for (var i = 0; i < v.Length; i++) ws3.Cell(r3, i + 1).Value = XLCellValue.FromObject(v[i]);
            r3++;
        }
        ws3.Columns().AdjustToContents();

        var ws4 = wb.Worksheets.Add("Stop log");
        Header(ws4, "Stop log", ["Machine", "Shift", "Stopped at", "Restarted at", "Minutes", "Reason", "Category", "Order", "Comment", "Entered by"]);
        var r4 = 5;
        foreach (var x in downtime.Stops.OrderBy(s => s.StartUtc))
        {
            object[] v = [x.DisplayName, x.ShiftCode ?? "", TimeZoneInfo.ConvertTimeFromUtc(x.StartUtc, tz).ToString("dd MMM HH:mm"),
                x.Ongoing ? "still stopped" : TimeZoneInfo.ConvertTimeFromUtc(x.EndUtc, tz).ToString("dd MMM HH:mm"), x.Minutes,
                x.ReasonName ?? "Not entered", x.Category ?? "", x.OrderNumber ?? "", x.Comment ?? "", x.EnteredBy ?? ""];
            for (var i = 0; i < v.Length; i++) ws4.Cell(r4, i + 1).Value = XLCellValue.FromObject(v[i]);
            r4++;
        }
        ws4.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
