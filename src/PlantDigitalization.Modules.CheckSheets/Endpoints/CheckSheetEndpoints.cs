using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.CheckSheets.Data;
using PlantDigitalization.Modules.CheckSheets.Domain;
using PlantDigitalization.Modules.CheckSheets.Services;
using PlantDigitalization.Platform.Contracts;
using P = PlantDigitalization.Modules.CheckSheets.CheckSheetPermissions;

namespace PlantDigitalization.Modules.CheckSheets.Endpoints;

public sealed record SignoffInput(
    Guid TemplateId,
    [property: Required, RegularExpression(@"^\d{4}-\d{2}$")] string Month,
    [property: StringLength(100)] string? Subject,
    [property: Required, MaxLength(10)] IReadOnlyList<SignoffEntry> Entries);

public sealed record SignoffEntry([property: Required, StringLength(60)] string Role, [property: StringLength(100)] string? Name, DateOnly? Date);

/// <summary>
/// The module's API under /api/checksheets/plants/{plantId}. Every endpoint declares its permission; reads go through the
/// View scope (plant, department, own), approvals through the approver rule, and writes through <see cref="SubmissionService"/>.
/// </summary>
public static class CheckSheetEndpoints
{
    private static readonly UploadPolicy PhotoPolicy = UploadPolicy.Of(8 * 1024 * 1024, UploadKind.Jpeg, UploadKind.Png, UploadKind.Webp);
    private const int MaxRangeDays = 400;

    /// <summary>The module's "department" scope rule.</summary>
    private static readonly IReadOnlyDictionary<string, Func<IReadOnlySet<string>, Expression<Func<Submission, bool>>>> Rules =
        new Dictionary<string, Func<IReadOnlySet<string>, Expression<Func<Submission, bool>>>>
        {
            [P.DepartmentScope] = values =>
            {
                var ids = values.Select(v => Guid.TryParse(v, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
                return s => s.DepartmentId != null && ids.Contains(s.DepartmentId.Value);
            },
        };

    private static IResult NoPlant() => Results.Problem(statusCode: 403, title: "You have no check-sheet access in this plant.");

    public static void Map(RouteGroupBuilder api)
    {
        var all = P.All.Select(p => p.Key).ToArray();
        var g = api.MapGroup("/plants/{plantId:guid}");

        // ------------------------------------------------------------------ what the screens need to start
        g.MapGet("/bootstrap", async (Guid plantId, CheckSheetContext ctx, CheckSheetsDbContext db, IUserDirectory users, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null) return NoPlant();
            var ct = http.RequestAborted;

            // the published version of every active form
            var templates = await db.TemplateVersions.AsNoTracking().Where(v => v.Status == VersionStatuses.Published && v.Template!.IsActive)
                .Include(v => v.Template).Include(v => v.Spec).Include(v => v.Fields).Include(v => v.Sections).ThenInclude(s => s.Points)
                .Include(v => v.Notes).Include(v => v.SignoffRoles).AsSplitQuery().OrderBy(v => v.Template!.SortOrder).ToListAsync(ct);
            var depts = await db.Departments.AsNoTracking().Include(d => d.Templates).Where(d => d.PlantId == plantId && d.IsActive).OrderBy(d => d.SortOrder).ToListAsync(ct);
            var approvers = me.Can(P.Settings) ? await users.WithPermissionAsync(P.Approve, plantId, ct) : Array.Empty<UserInfo>();

            return Results.Ok(new
            {
                Me = new
                {
                    me.UserId, me.Name, me.ShiftCode, me.EngineerName, me.ApproverUserId, me.ApproverName,
                    me.Profile?.EmployeeId, Designation = me.Profile?.Designation, DepartmentId = me.Department?.Id, DepartmentName = me.Department?.Name,
                    Can = P.All.Where(p => me.Can(p.Key)).Select(p => p.Key),
                    TemplateIds = me.TemplateIds,
                },
                Categories = await db.Categories.AsNoTracking().OrderBy(c => c.SortOrder).ToListAsync(ct),
                Templates = templates.Select(t => new
                {
                    Id = t.TemplateId, VersionId = t.Id, t.VersionNo, t.Template!.Key, t.DocCode, Wef = t.Wef.ToString("dd/MM/yyyy"), t.Title, t.Name,
                    t.Template.CategoryCode, t.Template.FormKind, t.PrintedDepartment,
                    t.DefaultItem, t.DefaultMachine, t.ShiftBased, t.SymbolMode, t.RequiresCheckedBy, t.CheckedByLabel, t.HasProduction, t.HasE1Sign,
                    t.HasLineIncharge, t.MachineNoSeparate, t.HideItem, t.ItemRow, t.Template.SortOrder, t.PrintLayout,
                    Fields = t.Fields.OrderBy(f => f.SortOrder).Select(f => new { f.Id, f.Key, f.Label, f.FieldType, f.IsRequired, f.Options, f.Unit, f.MinValue, f.MaxValue, f.Placement }),
                    Spec = t.Spec is null ? null : new { t.Spec.Label, t.Spec.Nominal, Plus = t.Spec.PlusTolerance, Minus = t.Spec.MinusTolerance, t.Spec.Min, t.Spec.Max,
                        t.Spec.ScaleMin, t.Spec.ScaleMax, t.Spec.Step, t.Spec.Unit },
                    Sections = t.Sections.OrderBy(s => s.SortOrder).Select(s => new
                    {
                        s.Id, s.Key, s.Title, s.RoleLabel, s.IsOptional,
                        Points = s.Points.Where(p => p.IsActive).OrderBy(p => p.SortOrder).Select(p => new { p.Id, p.Name, p.LocalName, p.Frequency, p.InputType, p.Unit, p.MinValue, p.MaxValue }),
                    }),
                    Notes = t.Notes.OrderBy(n => n.SortOrder).Select(n => n.Text),
                    Signoff = t.SignoffRoles.OrderBy(r => r.SortOrder).Select(r => r.RoleLabel),
                }),
                Reasons = await db.Reasons.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.Kind).ThenBy(r => r.SortOrder)
                    .Select(r => new { r.Kind, r.Text, r.RequiresDetail }).ToListAsync(ct),
                WasteCategories = await db.WasteCategories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Number).ToListAsync(ct),
                BreakdownCategories = await db.BreakdownCategories.AsNoTracking().OrderBy(c => c.SortOrder).ToListAsync(ct),
                Shifts = await db.Shifts.AsNoTracking().Where(s => s.PlantId == plantId).OrderBy(s => s.SortOrder)
                    .Select(s => new { s.Code, Start = s.StartTime.ToString("HH:mm"), End = s.EndTime.ToString("HH:mm"), s.Symbol }).ToListAsync(ct),
                Machines = await db.Machines.AsNoTracking().Where(m => m.PlantId == plantId && m.IsActive).OrderBy(m => m.SortOrder)
                    .Select(m => new { m.Id, m.Code, m.MachineType, m.SerialNo, m.Kind }).ToListAsync(ct),
                Items = await db.Items.AsNoTracking().Where(i => i.PlantId == plantId && i.IsActive).OrderBy(i => i.SortOrder).Select(i => i.Code).ToListAsync(ct),
                Departments = depts.Select(d => new { d.Id, d.Code, d.Name, d.HeadUserId, d.EngineerName, TemplateIds = d.Templates.Select(t => t.TemplateId) }),
                Approvers = approvers.Select(a => new { a.Id, a.DisplayName }),
            });
        }).RequireAnyPermission(all);

        // ------------------------------------------------------------------ submissions
        g.MapPost("/submissions", async (Guid plantId, SubmissionInput input, CheckSheetContext ctx, SubmissionService svc, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Fill)) return NoPlant();
            var r = await svc.CreateAsync(me, input, http.RequestAborted);
            return r.Submission is null
                ? ModuleResults.Invalid(r.Field!, r.Error!)
                : Results.Ok(new { r.Submission.Id, r.Submission.RecordNo, r.Submission.Status, r.Submission.ApproverName });
        }).RequirePermission(P.Fill);

        g.MapPost("/submissions/{id:guid}/photos", async (Guid plantId, Guid id, IFormFile file, CheckSheetContext ctx, CheckSheetsDbContext db,
            ISecureUploadService uploads, TimeProvider clock, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Fill)) return NoPlant();
            var s = await db.Submissions.FirstOrDefaultAsync(x => x.Id == id && x.PlantId == plantId && x.CreatedBy == me.UserId && x.Status != ApprovalStatuses.Approved, http.RequestAborted);
            if (s is null) return ModuleResults.NotFound();
            if (await db.Photos.CountAsync(p => p.SubmissionId == id, http.RequestAborted) >= 10) return ModuleResults.Invalid("file", "Up to 10 photos per record.");
            var up = await uploads.SaveAsync(CheckSheetsModule.Key, file, PhotoPolicy, http.RequestAborted);
            if (!up.Ok) return ModuleResults.Invalid("file", up.Error!);
            var photo = new SubmissionPhoto { SubmissionId = id, StoredFileId = up.File!.Id, FileName = up.File.OriginalName, CapturedUtc = clock.GetUtcNow().UtcDateTime };
            db.Photos.Add(photo);
            await db.SaveChangesAsync(http.RequestAborted);
            return Results.Ok(new { photo.Id, photo.FileName });
        }).RequirePermission(P.Fill).DisableAntiforgery();

        // Everything in a date range the user may see: the dashboard, monthly sheets and reports are built from this.
        g.MapGet("/submissions", async (Guid plantId, DateOnly? from, DateOnly? to, Guid? templateId, CheckSheetContext ctx, CheckSheetsDbContext db, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.View)) return NoPlant();
            var end = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var start = from ?? new DateOnly(end.Year, end.Month, 1);
            if (start > end) return ModuleResults.Invalid("from", "“From” date must be on or before “To” date.");
            if (end.DayNumber - start.DayNumber > MaxRangeDays) return ModuleResults.Invalid("from", $"Choose a range of at most {MaxRangeDays} days.");

            var q = me.Access.ScopeFor(P.View).Apply(db.Submissions.AsNoTracking(), Rules).Where(s => s.PlantId == plantId && s.EntryDate >= start && s.EntryDate <= end);
            if (templateId is { } tid) q = q.Where(s => s.TemplateId == tid);
            return Results.Ok(await Project(q.OrderBy(s => s.EntryDate).ThenBy(s => s.ShiftCode).ThenBy(s => s.RecordNo)).Take(20_000).ToListAsync(http.RequestAborted));
        }).RequirePermission(P.View);

        g.MapGet("/submissions/mine", async (Guid plantId, CheckSheetContext ctx, CheckSheetsDbContext db, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Fill)) return NoPlant();
            var q = db.Submissions.AsNoTracking().Where(s => s.PlantId == plantId && s.CreatedBy == me.UserId).OrderByDescending(s => s.CreatedUtc).Take(300);
            return Results.Ok(await Project(q).ToListAsync(http.RequestAborted));
        }).RequirePermission(P.Fill);

        g.MapGet("/submissions/{id:guid}", async (Guid plantId, Guid id, CheckSheetContext ctx, CheckSheetsDbContext db, SubmissionService svc, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null) return NoPlant();
            var visible = db.Submissions.AsNoTracking().Where(s => s.PlantId == plantId && (s.CreatedBy == me.UserId
                || (me.Can(P.Approve) && (me.SeesAllTeams || s.ApproverUserId == me.UserId))));
            var r = await Project(visible.Where(s => s.Id == id)).FirstOrDefaultAsync(http.RequestAborted);
            if (r is null && me.Can(P.View))
                r = await Project(me.Access.ScopeFor(P.View).Apply(db.Submissions.AsNoTracking(), Rules).Where(s => s.PlantId == plantId && s.Id == id)).FirstOrDefaultAsync(http.RequestAborted);
            if (r is null) return ModuleResults.NotFound();
            var history = await db.History.AsNoTracking().Where(h => h.SubmissionId == id).OrderBy(h => h.AtUtc)
                .Select(h => new { h.Action, h.ByName, h.AtUtc, h.Remark }).ToListAsync(http.RequestAborted);
            var canDecide = r.Status == ApprovalStatuses.Pending && r.CreatedBy != me.UserId && me.Can(P.Approve) && (me.SeesAllTeams || r.ApproverUserId == me.UserId);
            var version = await db.TemplateVersions.AsNoTracking().Where(v => v.Id == r.TemplateVersionId)
                .Select(v => new { v.VersionNo, v.DocCode, v.Name, v.Status }).FirstOrDefaultAsync(http.RequestAborted);
            return Results.Ok(new { Record = r, Version = version, History = history, CanDecide = canDecide, CanResubmit = r.CreatedBy == me.UserId && r.Status == ApprovalStatuses.Rejected });
        }).RequireAnyPermission(all);

        g.MapGet("/submissions/{id:guid}/photos/{photoId:guid}", async (Guid plantId, Guid id, Guid photoId, CheckSheetContext ctx, CheckSheetsDbContext db,
            ISecureUploadService uploads, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null) return NoPlant();
            var visible = await db.Submissions.AsNoTracking().AnyAsync(s => s.Id == id && s.PlantId == plantId && (s.CreatedBy == me.UserId
                || (me.Can(P.Approve) && (me.SeesAllTeams || s.ApproverUserId == me.UserId))), http.RequestAborted)
                || (me.Can(P.View) && await me.Access.ScopeFor(P.View).Apply(db.Submissions.AsNoTracking(), Rules).AnyAsync(s => s.Id == id && s.PlantId == plantId, http.RequestAborted));
            var photo = visible ? await db.Photos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == photoId && p.SubmissionId == id, http.RequestAborted) : null;
            if (photo is null) return ModuleResults.NotFound();
            var file = await uploads.OpenAsync(CheckSheetsModule.Key, photo.StoredFileId, http.RequestAborted);
            return file is null ? ModuleResults.NotFound() : SafeFileResults.InlineImage(file.Value.Info, file.Value.Content);
        }).RequireAnyPermission(all);

        // ------------------------------------------------------------------ approvals
        g.MapGet("/approvals", async (Guid plantId, string? status, CheckSheetContext ctx, SubmissionService svc, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Approve)) return NoPlant();
            var q = svc.Decidable(me).AsNoTracking();
            var counts = await q.GroupBy(s => s.Status).Select(x => new { Status = x.Key, Count = x.Count() }).ToListAsync(http.RequestAborted);
            if (!string.IsNullOrEmpty(status) && status != "all") q = q.Where(s => s.Status == status);
            var rows = await Project(q.OrderByDescending(s => s.CreatedUtc).Take(400)).ToListAsync(http.RequestAborted);
            return Results.Ok(new { Counts = counts, AllTeams = me.SeesAllTeams, Rows = rows });
        }).RequirePermission(P.Approve);

        g.MapPost("/submissions/{id:guid}/approve", (Guid plantId, Guid id, CheckSheetContext ctx, SubmissionService svc, HttpContext http) =>
            DecideAsync(plantId, id, true, null, ctx, svc, http)).RequirePermission(P.Approve);

        g.MapPost("/submissions/{id:guid}/reject", (Guid plantId, Guid id, DecisionInput input, CheckSheetContext ctx, SubmissionService svc, HttpContext http) =>
            DecideAsync(plantId, id, false, input.Remark, ctx, svc, http)).RequirePermission(P.Approve);

        g.MapPost("/approvals/approve-bulk", async (Guid plantId, BulkApproveInput input, CheckSheetContext ctx, SubmissionService svc, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Approve)) return NoPlant();
            var done = 0;
            var skipped = new List<string>();
            foreach (var id in input.Ids.Distinct())
            {
                var err = await svc.DecideAsync(me, id, true, null, http.RequestAborted);
                if (err is null) done++; else skipped.Add(err);
            }
            return Results.Ok(new { Approved = done, Skipped = skipped.Count });
        }).RequirePermission(P.Approve);

        g.MapPost("/submissions/{id:guid}/resubmit", async (Guid plantId, Guid id, CheckSheetContext ctx, SubmissionService svc, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Fill)) return NoPlant();
            var err = await svc.ResubmitAsync(me, id, http.RequestAborted);
            return err is null ? Results.NoContent() : err == "not-found" ? ModuleResults.NotFound() : Results.Problem(statusCode: 409, title: err);
        }).RequirePermission(P.Fill);

        // ------------------------------------------------------------------ monthly sign-off
        g.MapGet("/signoffs", async (Guid plantId, Guid templateId, string month, CheckSheetContext ctx, CheckSheetsDbContext db, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.View)) return NoPlant();
            if (!TryMonth(month, out var m)) return ModuleResults.Invalid("month", "Month must be yyyy-MM.");
            return Results.Ok(await db.Signoffs.AsNoTracking().Where(s => s.PlantId == plantId && s.TemplateId == templateId && s.Month == m)
                .Select(s => new { s.Subject, Role = s.RoleLabel, Name = s.SignerName, Date = s.SignDate }).ToListAsync(http.RequestAborted));
        }).RequirePermission(P.View);

        g.MapPut("/signoffs", async (Guid plantId, SignoffInput input, CheckSheetContext ctx, CheckSheetsDbContext db, IAuditWriter audit, TimeProvider clock, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !(me.Can(P.Approve) || me.Can(P.Settings))) return NoPlant();
            if (!TryMonth(input.Month, out var m)) return ModuleResults.Invalid("month", "Month must be yyyy-MM.");
            var roles = await db.TemplateSignoffRoles.AsNoTracking()
                .Where(r => db.TemplateVersions.Any(v => v.Id == r.TemplateVersionId && v.TemplateId == input.TemplateId)).Select(r => r.RoleLabel).ToListAsync(http.RequestAborted);
            if (input.Entries.Any(e => !roles.Contains(e.Role))) return ModuleResults.Invalid("entries", "Unknown sign-off box for this sheet.");
            var subject = input.Subject?.Trim() ?? "";
            var existing = await db.Signoffs.Where(s => s.PlantId == plantId && s.TemplateId == input.TemplateId && s.Month == m && s.Subject == subject).ToListAsync(http.RequestAborted);
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var e in input.Entries)
            {
                var row = existing.FirstOrDefault(x => x.RoleLabel == e.Role);
                if (string.IsNullOrWhiteSpace(e.Name)) { if (row is not null) db.Signoffs.Remove(row); continue; }
                row ??= db.Signoffs.Add(new MonthlySignoff { PlantId = plantId, TemplateId = input.TemplateId, Month = m, Subject = subject, RoleLabel = e.Role }).Entity;
                row.SignerName = e.Name.Trim();
                row.SignDate = e.Date ?? DateOnly.FromDateTime(now);
                row.SignedByUserId = me.UserId;
                row.UpdatedUtc = now;
            }
            await db.SaveChangesAsync(http.RequestAborted);
            await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.signoff.saved", "template", input.TemplateId.ToString(), plantId, new { input.Month, subject, input.Entries }, http.RequestAborted);
            return Results.NoContent();
        }).RequireAnyPermission(P.Approve, P.Settings);

        CheckSheetSettingsEndpoints.Map(g);
        FormEndpoints.Map(g);
        ExportEndpoints.Map(g);
    }

    private static async Task<IResult> DecideAsync(Guid plantId, Guid id, bool approve, string? remark, CheckSheetContext ctx, SubmissionService svc, HttpContext http)
    {
        var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
        if (me is null || !me.Can(P.Approve)) return NoPlant();
        var err = await svc.DecideAsync(me, id, approve, remark, http.RequestAborted);
        return err is null ? Results.NoContent()
            : err == "not-found" ? ModuleResults.NotFound()
            : err.StartsWith("You cannot", StringComparison.Ordinal) ? Results.Problem(statusCode: 403, title: err)
            : Results.Problem(statusCode: 409, title: err);
    }

    private static bool TryMonth(string? month, out DateOnly first)
    {
        first = default;
        return month is { Length: 7 } && DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", out first);
    }

    /// <summary>One submission as the screens use it: header, answers, readings, kind-specific details and photo ids.</summary>
    public sealed record SubmissionRow(
        Guid Id, long RecordNo, Guid TemplateId, string FormKind, DateOnly EntryDate, string? ShiftCode, string? ItemCode, string? MachineText, string? MachineNo,
        string? CheckedBy, string? EngineerName, string? E1Sign, string? LineIncharge, decimal? Production, string? Remarks, DateTime FilledAtUtc,
        Guid CreatedBy, string SubmittedByName, Guid? ApproverUserId, string? ApproverName, string Status, string? DecidedByName, DateTime? DecidedUtc,
        string? DecisionRemark, DateTime CreatedUtc, Guid? DepartmentId,
        List<ResponseRow> Responses, List<ReadingRow> Readings, List<PhotoRow> Photos, List<WasteRow> Waste, SliderRow? Slider, BreakdownRow? Breakdown,
        Guid TemplateVersionId, List<FieldRow> Fields);

    public sealed record FieldRow(string Key, string Label, string Value);

    public sealed record ResponseRow(Guid? PointId, string Sec, string SecTitle, string Point, string Freq, string Type, string Role, string Result,
        string? Value, string? Remark, string? Reason, string? ReasonDetail);
    public sealed record ReadingRow(int SampleNo, decimal Value, string Status, string? Reason, string? Remark);
    public sealed record PhotoRow(Guid Id, string FileName);
    public sealed record WasteRow(Guid WasteCategoryId, decimal Quantity);
    public sealed record SliderRow(TimeOnly Time, string From, string To, string Operator, string LineIncharge, string? Sign);
    public sealed record BreakdownRow(TimeOnly? StopTime, string Description, int Minutes, string Type, string? SpareParts, string? CorrectiveAction,
        string? LogRemarks, string? DoneBy, string? VerifiedBy, string? Loto, string? Quality, List<string> Categories);

    private static IQueryable<SubmissionRow> Project(IQueryable<Submission> q) => q.Select(s => new SubmissionRow(
        s.Id, s.RecordNo, s.TemplateId, s.FormKind, s.EntryDate, s.ShiftCode, s.ItemCode, s.MachineText, s.MachineNo,
        s.CheckedBy, s.EngineerName, s.E1Sign, s.LineIncharge, s.Production, s.Remarks, s.FilledAtUtc,
        s.CreatedBy, s.SubmittedByName, s.ApproverUserId, s.ApproverName, s.Status, s.DecidedByName, s.DecidedUtc, s.DecisionRemark, s.CreatedUtc, s.DepartmentId,
        s.Responses.OrderBy(r => r.SortOrder).Select(r => new ResponseRow(r.PointId, r.SectionKey, r.SectionTitle, r.PointName, r.Frequency, r.InputType, r.Role, r.Result,
            r.Value, r.Remark, r.Reason, r.ReasonDetail)).ToList(),
        s.Readings.OrderBy(r => r.SampleNo).Select(r => new ReadingRow(r.SampleNo, r.Value, r.Status, r.Reason, r.Remark)).ToList(),
        s.Photos.OrderBy(p => p.CapturedUtc).Select(p => new PhotoRow(p.Id, p.FileName)).ToList(),
        s.WasteQuantities.Select(w => new WasteRow(w.WasteCategoryId, w.Quantity)).ToList(),
        s.Slider == null ? null : new SliderRow(s.Slider.ChangeTime, s.Slider.SliderFrom, s.Slider.SliderTo, s.Slider.OperatorName, s.Slider.LineInchargeName, s.Slider.SignName),
        s.Breakdown == null ? null : new BreakdownRow(s.Breakdown.StopTime, s.Breakdown.Description, s.Breakdown.MinutesLost, s.Breakdown.BreakdownType,
            s.Breakdown.SpareParts, s.Breakdown.CorrectiveAction, s.Breakdown.LogRemarks, s.Breakdown.DoneBy, s.Breakdown.VerifiedBy, s.Breakdown.Loto,
            s.Breakdown.QualityAfterRepair, s.Breakdown.Problems.Select(p => p.CategoryCode).ToList()),
        s.TemplateVersionId, s.FieldValues.Select(f => new FieldRow(f.FieldKey, f.Label, f.Value)).ToList()));
}
