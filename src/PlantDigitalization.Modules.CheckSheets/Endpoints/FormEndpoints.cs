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

public sealed record ActiveInput(bool IsActive);

/// <summary>
/// The form builder's API (Admin Settings ▸ Forms). Forms are shared by every plant, so designing them is its own
/// permission (<see cref="P.FormDesign"/>), separate from a plant's admin settings.
/// </summary>
public static class FormEndpoints
{
    private static IResult Denied() => Results.Problem(statusCode: 403, title: "Only a form designer can change check sheet forms.");

    private static IResult Out(FormResult r) =>
        r.Error == "not-found" ? ModuleResults.NotFound()
        : r.Error is not null ? ModuleResults.Invalid(r.Field ?? "form", r.Error)
        : Results.Ok(new { VersionId = r.Id });

    public static void Map(RouteGroupBuilder g)
    {
        var f = g.MapGroup("/forms");

        // every form with its published and draft version
        f.MapGet("", async (Guid plantId, CheckSheetContext ctx, CheckSheetsDbContext db, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.FormDesign)) return Denied();
            var forms = await db.Templates.AsNoTracking().OrderBy(t => t.CategoryCode).ThenBy(t => t.SortOrder)
                .Select(t => new
                {
                    t.Id, t.Key, t.CategoryCode, t.FormKind, t.IsActive, t.SortOrder, t.UpdatedUtc,
                    Versions = t.Versions.OrderByDescending(v => v.VersionNo).Select(v => new
                    {
                        v.Id, v.VersionNo, v.Status, v.DocCode, v.Name, Wef = v.Wef.ToString("dd/MM/yyyy"), v.PrintLayout, v.ChangeNote, v.CreatedUtc, v.PublishedUtc, v.RetiredUtc,
                        Points = v.Sections.SelectMany(s => s.Points).Count(), Fields = v.Fields.Count,
                        Records = db.Submissions.Count(s => s.TemplateVersionId == v.Id),
                    }).ToList(),
                }).ToListAsync(http.RequestAborted);
            return Results.Ok(new { Forms = forms, Kinds = FormService.DesignableKinds, FieldTypes = FieldTypes.All });
        }).RequirePermission(P.FormDesign);

        // one version in full (to edit a draft, or to read an older version)
        f.MapGet("/{templateId:guid}/versions/{versionId:guid}", async (Guid plantId, Guid templateId, Guid versionId, CheckSheetContext ctx, FormService forms, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.FormDesign)) return Denied();
            var v = await forms.Full().FirstOrDefaultAsync(x => x.Id == versionId && x.TemplateId == templateId, http.RequestAborted);
            if (v is null) return ModuleResults.NotFound();
            return Results.Ok(new
            {
                v.Id, v.TemplateId, v.Template!.Key, v.Template.CategoryCode, v.Template.FormKind, v.VersionNo, v.Status,
                Definition = new
                {
                    v.DocCode, v.Wef, v.Title, v.Name, v.PrintedDepartment, v.DefaultItem, v.DefaultMachine, v.ShiftBased, v.SymbolMode, v.RequiresCheckedBy,
                    v.CheckedByLabel, v.HasProduction, v.HasE1Sign, v.HasLineIncharge, v.MachineNoSeparate, v.HideItem, v.ItemRow, v.PrintLayout, v.ChangeNote,
                    Spec = v.Spec is null ? null : new { v.Spec.Label, v.Spec.Nominal, Plus = v.Spec.PlusTolerance, Minus = v.Spec.MinusTolerance, v.Spec.ScaleMin, v.Spec.ScaleMax, v.Spec.Step, v.Spec.Unit },
                    Sections = v.Sections.OrderBy(s => s.SortOrder).Select(s => new
                    {
                        s.Key, s.Title, s.RoleLabel, s.IsOptional,
                        Points = s.Points.Where(p => p.IsActive).OrderBy(p => p.SortOrder).Select(p => new { p.Name, p.LocalName, p.Frequency, p.InputType, p.Unit, p.MinValue, p.MaxValue }),
                    }),
                    Fields = v.Fields.OrderBy(x => x.SortOrder).Select(x => new { x.Key, x.Label, x.FieldType, x.IsRequired, x.Options, x.Unit, x.MinValue, x.MaxValue, x.Placement }),
                    Notes = v.Notes.OrderBy(n => n.SortOrder).Select(n => n.Text),
                    Signoff = v.SignoffRoles.OrderBy(r => r.SortOrder).Select(r => r.RoleLabel),
                },
            });
        }).RequirePermission(P.FormDesign);

        f.MapPost("", async (Guid plantId, NewFormInput input, CheckSheetContext ctx, FormService forms, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.FormDesign)) return Denied();
            return Out(await forms.CreateFormAsync(input, me.UserId, http.RequestAborted));
        }).RequirePermission(P.FormDesign);

        f.MapPost("/{templateId:guid}/draft", async (Guid plantId, Guid templateId, CheckSheetContext ctx, FormService forms, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.FormDesign)) return Denied();
            return Out(await forms.DraftAsync(templateId, me.UserId, http.RequestAborted));
        }).RequirePermission(P.FormDesign);

        f.MapPut("/{templateId:guid}/versions/{versionId:guid}", async (Guid plantId, Guid templateId, Guid versionId, FormDefinitionInput input,
            CheckSheetContext ctx, FormService forms, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.FormDesign)) return Denied();
            return Out(await forms.SaveDraftAsync(templateId, versionId, input, http.RequestAborted));
        }).RequirePermission(P.FormDesign);

        f.MapPost("/{templateId:guid}/versions/{versionId:guid}/publish", async (Guid plantId, Guid templateId, Guid versionId,
            CheckSheetContext ctx, FormService forms, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.FormDesign)) return Denied();
            return Out(await forms.PublishAsync(templateId, versionId, me.UserId, http.RequestAborted));
        }).RequirePermission(P.FormDesign);

        f.MapDelete("/{templateId:guid}/versions/{versionId:guid}", async (Guid plantId, Guid templateId, Guid versionId,
            CheckSheetContext ctx, FormService forms, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.FormDesign)) return Denied();
            return Out(await forms.DiscardDraftAsync(templateId, versionId, http.RequestAborted));
        }).RequirePermission(P.FormDesign);

        f.MapPut("/{templateId:guid}/active", async (Guid plantId, Guid templateId, ActiveInput input, CheckSheetContext ctx, FormService forms, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.FormDesign)) return Denied();
            return Out(await forms.SetActiveAsync(templateId, input.IsActive, http.RequestAborted));
        }).RequirePermission(P.FormDesign);
    }
}
