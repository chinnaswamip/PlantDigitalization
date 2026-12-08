using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using PlantDigitalization.Modules.MachineMonitoring.Access;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Health;
using PlantDigitalization.Modules.MachineMonitoring.Layouts;
using PlantDigitalization.Modules.MachineMonitoring.Live;
using PlantDigitalization.Modules.MachineMonitoring.Machines;
using PlantDigitalization.Modules.MachineMonitoring.Reports;
using PlantDigitalization.Platform.Contracts;
using P = PlantDigitalization.Modules.MachineMonitoring.Access.MonitoringPermissions;

namespace PlantDigitalization.Modules.MachineMonitoring.Endpoints;

/// <summary>
/// The module's API under /api/monitoring. Every endpoint declares its permission; every machine it touches comes
/// through <see cref="MachineAccessService"/>, i.e. the user's plants and data scope.
/// </summary>
public static class MonitoringEndpoints
{
    private const string Module = P.ModuleKey;

    public static object LayoutDto(FloorLayout l, ISet<Guid>? visible = null) => new
    {
        l.Id, l.PlantId, l.Name, l.Rows, l.Columns, l.SortOrder, l.IsDefault, l.Version, l.UpdatedUtc,
        // A cell for a machine this user may not see is dropped, so the board cannot leak it.
        Cells = l.Cells
            .Where(c => visible is null || c.MachineId is null || visible.Contains(c.MachineId.Value))
            .OrderBy(c => c.Row).ThenBy(c => c.Column)
            .Select(c => new { c.Row, c.Column, c.MachineId, c.Label }),
    };

    /// <summary>The tower as the board draws it. Topics stay on the admin side.</summary>
    public static object LampsDto(Machine m) => m.Lamps.OrderBy(l => l.Position).Select(l => new { l.Position, l.Color, l.Signal });

    private static IResult NoPlant() => Results.Problem(statusCode: 403, title: "You do not have access to this plant.");

    public static void Map(RouteGroupBuilder api)
    {
        MapViews(api);
        MapAdmin(api.MapGroup("/admin/plants/{plantId:guid}"));
    }

    // ------------------------------------------------------------------ views

    private static void MapViews(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/plants/{plantId:guid}");

        g.MapGet("/floor", async (Guid plantId, ICurrentAccess current, MachineAccessService access, LayoutService layouts, LiveStateCache live, HttpContext http) =>
        {
            var profile = await current.GetAsync(http.RequestAborted);
            if (!profile.Has(P.FloorView, plantId)) return NoPlant();

            var machines = await access.VisibleMachinesAsync(profile, P.FloorView, plantId, ct: http.RequestAborted);
            var visible = machines.Select(m => m.Id).ToHashSet();
            var boards = await layouts.ListAsync(plantId);

            return Results.Ok(new
            {
                Machines = machines.Select(m => new { m.Id, m.MachineNumber, m.DisplayName, Lamps = LampsDto(m), m.LineId, m.SortOrder, State = live.Get(m.Id) }),
                // Only the boards this user has machines on; an empty board means nothing to them.
                Layouts = boards.Where(l => l.Cells.Any(c => c.MachineId is { } id && visible.Contains(id)))
                    .Select(l => LayoutDto(l, visible)),
                ServerTimeUtc = DateTime.UtcNow,
            });
        }).RequirePermission(P.FloorView);

        g.MapGet("/reports/period", async (Guid plantId, DateOnly? from, DateOnly? to, Guid[]? machineIds, Guid[]? layoutIds, HttpContext http,
            ICurrentAccess current, IOrganisationDirectory org, MachineAccessService access, LayoutService layouts, ReportService reports) =>
        {
            var built = await BuildReportAsync(new ReportQuery(plantId, from, to, machineIds, layoutIds), http, current, org, access, layouts, reports, P.ReportsView);
            return built.Error ?? Results.Ok(built.Report);
        }).RequirePermission(P.ReportsView);

        g.MapGet("/reports/period/export", async (Guid plantId, DateOnly? from, DateOnly? to, Guid[]? machineIds, Guid[]? layoutIds, string? format,
            HttpContext http, ICurrentAccess current, IOrganisationDirectory org, MachineAccessService access, LayoutService layouts, ReportService reports,
            IAuditWriter audit, IBrandingProvider branding) =>
        {
            var built = await BuildReportAsync(new ReportQuery(plantId, from, to, machineIds, layoutIds), http, current, org, access, layouts, reports, P.ReportsExport);
            if (built.Error is not null) return built.Error;

            var report = built.Report!;
            var plant = built.Plant!;
            var tz = plant.ResolveTimeZone();
            var b = branding.Current;
            var csv = string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
            var span = report.From == report.To ? $"{report.From:yyyy-MM-dd}" : $"{report.From:yyyy-MM-dd}_to_{report.To:yyyy-MM-dd}";
            var file = $"machine-report-{plant.Code}-{span}.{(csv ? "csv" : "xlsx")}";
            await audit.WriteAsync(Module, "monitoring.report-exported", "report", $"period:{span}", plantId,
                new { format = csv ? "csv" : "xlsx", from = report.From, to = report.To, machines = report.Machines.Count, layoutIds, machineIds }, http.RequestAborted);

            return csv
                ? Results.File(ReportExporter.ToCsv(report, tz), "text/csv", file)
                : Results.File(ReportExporter.ToExcel(report, new ExportHeader(b.CustomerName, plant.Name,
                        $"{b.ProductName}, a {b.VendorFullName} product", http.User.GetUserName(), built.Filter), tz),
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file);
        }).RequirePermission(P.ReportsExport);

        g.MapGet("/health", async (Guid plantId, HttpContext http, ICurrentAccess current, MachineAccessService access, HealthService health) =>
        {
            var profile = await current.GetAsync(http.RequestAborted);
            if (!profile.Has(P.HealthView, plantId)) return NoPlant();
            var machines = await access.VisibleMachinesAsync(profile, P.HealthView, plantId, ct: http.RequestAborted);
            return Results.Ok(await health.BuildAsync(machines));
        }).RequirePermission(P.HealthView);

        api.MapGet("/machines/{machineId:guid}/heartbeats", async (Guid machineId, int? limit, HttpContext http,
            ICurrentAccess current, MachineAccessService access, HealthService health) =>
        {
            var profile = await current.GetAsync(http.RequestAborted);
            var visible = await access.VisibleMachineIdsAsync(profile, P.HealthView, http.RequestAborted);
            if (!visible.Contains(machineId)) return ModuleResults.NotFound();
            return Results.Ok(await health.RecentHeartbeatsAsync(machineId, Math.Clamp(limit ?? 25, 1, 500)));
        }).RequirePermission(P.HealthView);
    }

    private sealed record ReportQuery(Guid PlantId, DateOnly? From, DateOnly? To, Guid[]? MachineIds, Guid[]? LayoutIds);

    private sealed record BuiltReport(IResult? Error, PeriodReport? Report = null, PlantInfo? Plant = null, string Filter = "");

    /// <summary>
    /// Resolves the selection against what this user may see: the boards they have machines on, then the machines
    /// on the chosen boards, then the chosen machines. Nothing outside the user's access is reported, whatever ids are sent.
    /// </summary>
    private static async Task<BuiltReport> BuildReportAsync(ReportQuery q, HttpContext http, ICurrentAccess current, IOrganisationDirectory org,
        MachineAccessService access, LayoutService layoutService, ReportService reports, string permission)
    {
        var profile = await current.GetAsync(http.RequestAborted);
        if (!profile.Has(permission, q.PlantId)) return new(NoPlant());

        var plant = await org.FindPlantAsync(q.PlantId, http.RequestAborted);
        if (plant is null) return new(ModuleResults.NotFound());

        var tz = plant.ResolveTimeZone();
        var today = ReportService.Today(tz, DateTime.UtcNow);
        var from = q.From ?? q.To ?? today;
        var to = q.To ?? from;
        if (to < from) return new(ModuleResults.Invalid("to", "The end date is before the start date."));
        if (to > today) return new(ModuleResults.Invalid("to", "A report cannot run into the future."));
        if (to.DayNumber - from.DayNumber + 1 > ReportService.MaxDays) return new(ModuleResults.Invalid("from", $"A report covers at most {ReportService.MaxDays} days."));

        var machines = await access.VisibleMachinesAsync(profile, permission, q.PlantId, ct: http.RequestAborted);
        var visible = machines.Select(m => m.Id).ToHashSet();
        var boards = (await layoutService.ListAsync(q.PlantId))
            .Select(l => new PeriodLayout(l.Id, l.Name, l.Cells.Where(c => c.MachineId is { } id && visible.Contains(id)).Select(c => c.MachineId!.Value).ToHashSet()))
            .Where(l => l.MachineIds.Count > 0)
            .ToList();

        var filter = new List<string>();
        if (q.LayoutIds is { Length: > 0 } layoutIds)
        {
            var chosen = boards.Where(l => layoutIds.Contains(l.Id)).ToList();
            var onChosen = chosen.SelectMany(l => l.MachineIds).ToHashSet();
            machines = machines.Where(m => onChosen.Contains(m.Id)).ToList();
            boards = chosen;
            filter.Add("Layouts: " + string.Join(", ", chosen.Select(l => l.Name)));
        }
        if (q.MachineIds is { Length: > 0 } machineIds)
        {
            machines = machines.Where(m => machineIds.Contains(m.Id)).ToList();
            filter.Add("Machines: " + string.Join(", ", machines.Select(m => m.DisplayName)));
        }

        var report = await reports.BuildPeriodAsync(plant, machines, boards, from, to, http.RequestAborted);
        return new(null, report, plant, filter.Count > 0 ? string.Join("; ", filter) : "All machines");
    }

    // ------------------------------------------------------------------ admin

    private static void MapAdmin(RouteGroupBuilder p)
    {
        p.MapGet("/machines", async (Guid plantId, HttpContext http, ICurrentAccess current, MachineAdminService svc) =>
        {
            if (!(await current.GetAsync(http.RequestAborted)).Has(P.MachinesManage, plantId)) return NoPlant();
            return Results.Ok((await svc.ListAsync(plantId)).Select(AdminMachineDto));
        }).RequirePermission(P.MachinesManage);

        p.MapPost("/machines", (Guid plantId, MachineInput input, HttpContext http, ICurrentAccess current, MachineAdminService svc, IAuditWriter audit) =>
            SaveMachineAsync(plantId, null, input, http, current, svc, audit)).RequirePermission(P.MachinesManage);

        p.MapPut("/machines/{id:guid}", (Guid plantId, Guid id, MachineInput input, HttpContext http, ICurrentAccess current, MachineAdminService svc, IAuditWriter audit) =>
            SaveMachineAsync(plantId, id, input, http, current, svc, audit)).RequirePermission(P.MachinesManage);

        p.MapGet("/layouts", async (Guid plantId, HttpContext http, ICurrentAccess current, LayoutService svc) =>
        {
            if (!(await current.GetAsync(http.RequestAborted)).Has(P.LayoutsManage, plantId)) return NoPlant();
            return Results.Ok((await svc.ListAsync(plantId)).Select(l => LayoutDto(l)));
        }).RequirePermission(P.LayoutsManage);

        p.MapPost("/layouts", (Guid plantId, LayoutInput input, HttpContext http, ICurrentAccess current, LayoutService svc, IAuditWriter audit) =>
            SaveLayoutAsync(plantId, null, input, http, current, svc, audit)).RequirePermission(P.LayoutsManage);

        p.MapPut("/layouts/{id:guid}", (Guid plantId, Guid id, LayoutInput input, HttpContext http, ICurrentAccess current, LayoutService svc, IAuditWriter audit) =>
            SaveLayoutAsync(plantId, id, input, http, current, svc, audit)).RequirePermission(P.LayoutsManage);

        p.MapDelete("/layouts/{id:guid}", async (Guid plantId, Guid id, HttpContext http, ICurrentAccess current, LayoutService svc, IAuditWriter audit) =>
        {
            if (!(await current.GetAsync(http.RequestAborted)).Has(P.LayoutsManage, plantId)) return NoPlant();
            if (!await svc.DeleteAsync(plantId, id)) return ModuleResults.NotFound();
            await audit.WriteAsync(Module, "monitoring.layout-deleted", "layout", id.ToString(), plantId, ct: http.RequestAborted);
            return Results.NoContent();
        }).RequirePermission(P.LayoutsManage);
    }

    private static object AdminMachineDto(Machine m) => new
    {
        m.Id, m.PlantId, m.LineId, m.MachineNumber, m.DisplayName, m.SortOrder, m.IsActive, m.HeartbeatTopic,
        Lamps = m.Lamps.OrderBy(l => l.Position).Select(l => new { l.Position, l.Color, l.Signal, l.Topic }),
    };

    private static async Task<IResult> SaveMachineAsync(Guid plantId, Guid? id, MachineInput input, HttpContext http, ICurrentAccess current,
        MachineAdminService svc, IAuditWriter audit)
    {
        if (!(await current.GetAsync(http.RequestAborted)).Has(P.MachinesManage, plantId)) return NoPlant();
        var result = await svc.SaveAsync(input with { Id = id, PlantId = plantId });
        if (result.Ok)
            await audit.WriteAsync(Module, "monitoring.machine-saved", "machine", result.Value!.Id.ToString(), plantId,
                input with { Id = result.Value.Id, PlantId = plantId }, http.RequestAborted);
        return ToResult(result, AdminMachineDto);
    }

    private static async Task<IResult> SaveLayoutAsync(Guid plantId, Guid? id, LayoutInput input, HttpContext http, ICurrentAccess current,
        LayoutService svc, IAuditWriter audit)
    {
        var profile = await current.GetAsync(http.RequestAborted);
        if (!profile.Has(P.LayoutsManage, plantId)) return NoPlant();
        var result = await svc.SaveAsync(input with { Id = id, PlantId = plantId }, profile.UserId);
        if (result.Ok)
            await audit.WriteAsync(Module, "monitoring.layout-saved", "layout", result.Value!.Id.ToString(), plantId,
                new { result.Value.Name, result.Value.Rows, result.Value.Columns, cells = result.Value.Cells.Count, result.Value.IsDefault }, http.RequestAborted);
        return ToResult(result, l => LayoutDto(l));
    }

    private static IResult ToResult<T>(ServiceResult<T> r, Func<T, object> map) =>
        r.NotFound ? ModuleResults.NotFound()
        : r.Conflict ? Results.Problem(statusCode: 409, title: "Someone else saved this in the meantime. Reload and try again.")
        : r.Errors.Count > 0 ? Results.ValidationProblem(r.Errors)
        : Results.Ok(map(r.Value!));
}
