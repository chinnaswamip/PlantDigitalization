using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.CheckSheets.Data;
using PlantDigitalization.Modules.CheckSheets.Domain;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.CheckSheets.Services;

// ------------------------------------------------------------------------------------- what the form builder sends

public sealed record SpecInput(
    [property: Required, StringLength(100)] string Label,
    decimal Nominal, [property: Range(0, 1000)] decimal Plus, [property: Range(0, 1000)] decimal Minus,
    decimal ScaleMin, decimal ScaleMax, [property: Range(0.0001, 100)] decimal Step,
    [property: Required, StringLength(16)] string Unit);

public sealed record PointInput(
    [property: Required, StringLength(200)] string Name,
    [property: StringLength(200)] string? LocalName,
    [property: Required, StringLength(10)] string Frequency,
    [property: Required, StringLength(10)] string InputType,
    [property: StringLength(20)] string? Unit,
    decimal? MinValue, decimal? MaxValue);

public sealed record SectionInput(
    [property: Required, StringLength(16)] string Key,
    [property: Required, StringLength(200)] string Title,
    [property: StringLength(60)] string? RoleLabel,
    bool IsOptional,
    [property: Required, MaxLength(200)] IReadOnlyList<PointInput> Points);

public sealed record FieldDefInput(
    [property: Required, StringLength(40)] string Key,
    [property: Required, StringLength(100)] string Label,
    [property: Required, StringLength(12)] string FieldType,
    bool IsRequired,
    [property: MaxLength(100)] IReadOnlyList<string>? Options,
    [property: StringLength(20)] string? Unit,
    decimal? MinValue, decimal? MaxValue,
    [property: StringLength(8)] string? Placement);

/// <summary>Everything that is printed and checked on one version of a form.</summary>
public sealed record FormDefinitionInput(
    [property: Required, StringLength(40)] string DocCode,
    DateOnly Wef,
    [property: Required, StringLength(300)] string Title,
    [property: Required, StringLength(200)] string Name,
    [property: Required, StringLength(100)] string PrintedDepartment,
    [property: StringLength(40)] string? DefaultItem,
    [property: StringLength(60)] string? DefaultMachine,
    bool ShiftBased,
    [property: Required, StringLength(8)] string SymbolMode,
    bool RequiresCheckedBy,
    [property: StringLength(60)] string? CheckedByLabel,
    bool HasProduction, bool HasE1Sign, bool HasLineIncharge, bool MachineNoSeparate, bool HideItem, bool ItemRow,
    [property: Required, StringLength(40)] string PrintLayout,
    [property: StringLength(1000)] string? ChangeNote,
    SpecInput? Spec,
    [property: Required, MaxLength(20)] IReadOnlyList<SectionInput> Sections,
    [property: MaxLength(30)] IReadOnlyList<FieldDefInput>? Fields,
    [property: MaxLength(10)] IReadOnlyList<string>? Notes,
    [property: MaxLength(6)] IReadOnlyList<string>? Signoff);

public sealed record NewFormInput(
    [property: Required, StringLength(40)] string Key,
    [property: Required, StringLength(32)] string CategoryCode,
    [property: Required, StringLength(16)] string FormKind,
    [property: Required] FormDefinitionInput Definition);

/// <summary>A result, or the first problem in plain words with the field it belongs to.</summary>
public sealed record FormResult(Guid? Id, string? Field, string? Error)
{
    public static FormResult Ok(Guid id) => new(id, null, null);
    public static FormResult Fail(string field, string error) => new(null, field, error);
    public static readonly FormResult NotFound = new(null, null, "not-found");
}

/// <summary>
/// Designing forms: a new form starts as draft version 1; a change to a published form is made in a draft copy of it;
/// publishing the draft retires the version before it. Published versions are never edited, so every record keeps
/// showing exactly the form it was filled on.
/// </summary>
public sealed partial class FormService(CheckSheetsDbContext db, IAuditWriter audit, TimeProvider clock)
{
    /// <summary>Forms the builder can create. Slider, breakdown and waste are registers with their own screens and tables.</summary>
    public static readonly IReadOnlySet<string> DesignableKinds = new HashSet<string> { FormKinds.Grid, FormKinds.FiveS };

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,39}$")] private static partial Regex FormKeyRx();
    [GeneratedRegex("^[a-z][a-z0-9_]{0,15}$")] private static partial Regex SectionKeyRx();
    [GeneratedRegex("^[a-z][a-z0-9_]{0,39}$")] private static partial Regex FieldKeyRx();

    public async Task<FormResult> CreateFormAsync(NewFormInput input, Guid userId, CancellationToken ct)
    {
        var key = input.Key.Trim().ToLowerInvariant();
        if (!FormKeyRx().IsMatch(key)) return FormResult.Fail("key", "Key: 2–40 lower-case letters, digits or dashes, e.g. \"ivaf40\".");
        if (await db.Templates.AnyAsync(t => t.Key == key, ct)) return FormResult.Fail("key", "A form with that key already exists.");
        if (!await db.Categories.AnyAsync(c => c.Code == input.CategoryCode, ct)) return FormResult.Fail("categoryCode", "Choose a category.");
        if (!DesignableKinds.Contains(input.FormKind)) return FormResult.Fail("formKind", "New forms are check sheets (grid) or 5S inspections.");

        var now = clock.GetUtcNow().UtcDateTime;
        var order = (await db.Templates.Where(t => t.CategoryCode == input.CategoryCode).MaxAsync(t => (int?)t.SortOrder, ct) ?? 0) + 1;
        var t = new Template { Key = key, CategoryCode = input.CategoryCode, FormKind = input.FormKind, SortOrder = order, CreatedUtc = now, UpdatedUtc = now };
        var v = new TemplateVersion { TemplateId = t.Id, VersionNo = 1, Status = VersionStatuses.Draft, CreatedUtc = now, CreatedBy = userId };
        if (Apply(t, v, input.Definition) is { } err) return err;
        t.Versions.Add(v);
        db.Templates.Add(t);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.form.created", "form", t.Id.ToString(), null, new { key, input.CategoryCode, input.FormKind, v.DocCode }, ct);
        return FormResult.Ok(v.Id);
    }

    /// <summary>The form's open draft, or a new draft copied from the published version.</summary>
    public async Task<FormResult> DraftAsync(Guid templateId, Guid userId, CancellationToken ct)
    {
        var t = await db.Templates.FirstOrDefaultAsync(x => x.Id == templateId, ct);
        if (t is null) return FormResult.NotFound;
        if (await db.TemplateVersions.Where(v => v.TemplateId == templateId && v.Status == VersionStatuses.Draft).Select(v => (Guid?)v.Id).FirstOrDefaultAsync(ct) is { } open)
            return FormResult.Ok(open);
        var src = await Full().Where(v => v.TemplateId == templateId && v.Status == VersionStatuses.Published).FirstOrDefaultAsync(ct)
            ?? await Full().Where(v => v.TemplateId == templateId).OrderByDescending(v => v.VersionNo).FirstOrDefaultAsync(ct);
        if (src is null) return FormResult.NotFound;

        var now = clock.GetUtcNow().UtcDateTime;
        var next = await db.TemplateVersions.Where(v => v.TemplateId == templateId).MaxAsync(v => v.VersionNo, ct) + 1;
        var d = Copy(src, next, now, userId);
        db.TemplateVersions.Add(d);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.form.draft-created", "form", templateId.ToString(), null, new { t.Key, from = src.VersionNo, to = next }, ct);
        return FormResult.Ok(d.Id);
    }

    public async Task<FormResult> SaveDraftAsync(Guid templateId, Guid versionId, FormDefinitionInput input, CancellationToken ct)
    {
        var v = await Full().AsTracking().FirstOrDefaultAsync(x => x.Id == versionId && x.TemplateId == templateId, ct);
        if (v is null) return FormResult.NotFound;
        if (v.Status != VersionStatuses.Draft) return FormResult.Fail("status", "Only a draft can be changed. Create a new draft from the published version.");
        // replace the whole definition (children are deleted by cascade)
        db.TemplateSections.RemoveRange(v.Sections);
        db.TemplateFields.RemoveRange(v.Fields);
        db.TemplateNotes.RemoveRange(v.Notes);
        db.TemplateSignoffRoles.RemoveRange(v.SignoffRoles);
        if (v.Spec is not null) db.TemplateSpecs.Remove(v.Spec);
        await db.SaveChangesAsync(ct);
        v.Sections = new(); v.Fields = new(); v.Notes = new(); v.SignoffRoles = new(); v.Spec = null;
        if (Apply(v.Template!, v, input) is { } err) return err;
        // the new rows carry their own ids, so they are added explicitly (otherwise EF would take them for existing rows)
        db.TemplateSections.AddRange(v.Sections);
        db.TemplateFields.AddRange(v.Fields);
        db.TemplateNotes.AddRange(v.Notes);
        db.TemplateSignoffRoles.AddRange(v.SignoffRoles);
        if (v.Spec is not null) db.TemplateSpecs.Add(v.Spec);
        v.Template!.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return FormResult.Ok(v.Id);
    }

    public async Task<FormResult> PublishAsync(Guid templateId, Guid versionId, Guid userId, CancellationToken ct)
    {
        var v = await db.TemplateVersions.Include(x => x.Template).Include(x => x.Sections).ThenInclude(s => s.Points)
            .FirstOrDefaultAsync(x => x.Id == versionId && x.TemplateId == templateId, ct);
        if (v is null) return FormResult.NotFound;
        if (v.Status != VersionStatuses.Draft) return FormResult.Fail("status", "Only a draft can be published.");
        if (v.Template!.FormKind is FormKinds.Grid or FormKinds.FiveS or FormKinds.Slider && !v.Sections.Any(s => s.Points.Any()))
            return FormResult.Fail("sections", "Add at least one check point before publishing.");

        var now = clock.GetUtcNow().UtcDateTime;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var current = await db.TemplateVersions.FirstOrDefaultAsync(x => x.TemplateId == templateId && x.Status == VersionStatuses.Published, ct);
        if (current is not null)
        {
            current.Status = VersionStatuses.Retired;
            current.RetiredUtc = now;
            await db.SaveChangesAsync(ct);
        }
        v.Status = VersionStatuses.Published;
        v.PublishedUtc = now;
        v.PublishedBy = userId;
        v.Template.UpdatedUtc = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.form.published", "form", templateId.ToString(), null,
            new { v.Template.Key, v.VersionNo, v.DocCode, replaced = current?.VersionNo, v.ChangeNote }, ct);
        return FormResult.Ok(v.Id);
    }

    public async Task<FormResult> DiscardDraftAsync(Guid templateId, Guid versionId, CancellationToken ct)
    {
        var v = await db.TemplateVersions.FirstOrDefaultAsync(x => x.Id == versionId && x.TemplateId == templateId, ct);
        if (v is null) return FormResult.NotFound;
        if (v.Status != VersionStatuses.Draft) return FormResult.Fail("status", "Only a draft can be discarded.");
        var neverPublished = !await db.TemplateVersions.AnyAsync(x => x.TemplateId == templateId && x.Id != versionId, ct);
        db.TemplateVersions.Remove(v);
        if (neverPublished && await db.Templates.FirstOrDefaultAsync(t => t.Id == templateId, ct) is { } t) db.Templates.Remove(t);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.form.draft-discarded", "form", templateId.ToString(), null, new { v.VersionNo, formRemoved = neverPublished }, ct);
        return FormResult.Ok(templateId);
    }

    /// <summary>Withdraws a form from entry (history stays readable) or brings it back.</summary>
    public async Task<FormResult> SetActiveAsync(Guid templateId, bool active, CancellationToken ct)
    {
        var t = await db.Templates.FirstOrDefaultAsync(x => x.Id == templateId, ct);
        if (t is null) return FormResult.NotFound;
        t.IsActive = active;
        t.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(CheckSheetsModule.Key, active ? "checksheets.form.restored" : "checksheets.form.withdrawn", "form", templateId.ToString(), null, new { t.Key }, ct);
        return FormResult.Ok(templateId);
    }

    public IQueryable<TemplateVersion> Full() =>
        db.TemplateVersions.AsNoTracking().Include(v => v.Template).Include(v => v.Spec).Include(v => v.Fields)
            .Include(v => v.Sections).ThenInclude(s => s.Points).Include(v => v.Notes).Include(v => v.SignoffRoles).AsSplitQuery();

    // ------------------------------------------------------------------------------------------------

    private static TemplateVersion Copy(TemplateVersion s, int versionNo, DateTime now, Guid userId)
    {
        var d = new TemplateVersion
        {
            TemplateId = s.TemplateId, VersionNo = versionNo, Status = VersionStatuses.Draft, DocCode = s.DocCode, Wef = s.Wef, Title = s.Title, Name = s.Name,
            PrintedDepartment = s.PrintedDepartment, DefaultItem = s.DefaultItem, DefaultMachine = s.DefaultMachine, ShiftBased = s.ShiftBased,
            SymbolMode = s.SymbolMode, RequiresCheckedBy = s.RequiresCheckedBy, CheckedByLabel = s.CheckedByLabel, HasProduction = s.HasProduction,
            HasE1Sign = s.HasE1Sign, HasLineIncharge = s.HasLineIncharge, MachineNoSeparate = s.MachineNoSeparate, HideItem = s.HideItem, ItemRow = s.ItemRow,
            PrintLayout = s.PrintLayout, CreatedUtc = now, CreatedBy = userId,
        };
        if (s.Spec is { } sp)
            d.Spec = new TemplateSpec { TemplateVersionId = d.Id, Label = sp.Label, Nominal = sp.Nominal, PlusTolerance = sp.PlusTolerance, MinusTolerance = sp.MinusTolerance,
                ScaleMin = sp.ScaleMin, ScaleMax = sp.ScaleMax, Step = sp.Step, Unit = sp.Unit };
        foreach (var sec in s.Sections.OrderBy(x => x.SortOrder))
        {
            var ns = new TemplateSection { TemplateVersionId = d.Id, Key = sec.Key, Title = sec.Title, RoleLabel = sec.RoleLabel, IsOptional = sec.IsOptional, SortOrder = sec.SortOrder };
            ns.Points.AddRange(sec.Points.Where(p => p.IsActive).OrderBy(p => p.SortOrder).Select(p => new TemplatePoint
            {
                SectionId = ns.Id, Name = p.Name, LocalName = p.LocalName, Frequency = p.Frequency, InputType = p.InputType, Unit = p.Unit,
                MinValue = p.MinValue, MaxValue = p.MaxValue, SortOrder = p.SortOrder,
            }));
            d.Sections.Add(ns);
        }
        d.Fields.AddRange(s.Fields.OrderBy(f => f.SortOrder).Select(f => new TemplateField
        {
            TemplateVersionId = d.Id, Key = f.Key, Label = f.Label, FieldType = f.FieldType, IsRequired = f.IsRequired, Options = f.Options.ToList(),
            Unit = f.Unit, MinValue = f.MinValue, MaxValue = f.MaxValue, Placement = f.Placement, SortOrder = f.SortOrder,
        }));
        d.Notes.AddRange(s.Notes.OrderBy(n => n.SortOrder).Select(n => new TemplateNote { TemplateVersionId = d.Id, Text = n.Text, SortOrder = n.SortOrder }));
        d.SignoffRoles.AddRange(s.SignoffRoles.OrderBy(r => r.SortOrder).Select(r => new TemplateSignoffRole { TemplateVersionId = d.Id, RoleLabel = r.RoleLabel, SortOrder = r.SortOrder }));
        return d;
    }

    /// <summary>Validates the definition and writes it into the (draft) version.</summary>
    private static FormResult? Apply(Template t, TemplateVersion v, FormDefinitionInput d)
    {
        static string? Opt(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (d.SymbolMode is not (SymbolModes.Shift or SymbolModes.Ok or SymbolModes.OkNg)) return FormResult.Fail("symbolMode", "Choose how results are ticked.");
        if (d.PrintLayout != PrintLayouts.Standard && d.PrintLayout != PrintLayouts.PaperPrefix + t.Key)
            return FormResult.Fail("printLayout", "Print layout is the standard layout, or this form's own paper layout.");
        if (d.Spec is { } sp && (t.FormKind != FormKinds.Grid || sp.ScaleMin >= sp.ScaleMax || sp.Nominal - sp.Minus < sp.ScaleMin || sp.Nominal + sp.Plus > sp.ScaleMax))
            return FormResult.Fail("spec", "The measured value needs a grid form, and the standard (nominal ± tolerance) must lie inside the printed scale.");
        if (t.FormKind is FormKinds.Grid or FormKinds.FiveS or FormKinds.Slider && d.Sections.Count == 0) return FormResult.Fail("sections", "Add at least one section.");
        if (t.FormKind is FormKinds.Breakdown or FormKinds.Waste && d.Sections.Count > 0) return FormResult.Fail("sections", "This register has no check points.");
        if (d.Sections.Select(s => s.Key).Distinct().Count() != d.Sections.Count) return FormResult.Fail("sections", "Each section needs its own key.");
        foreach (var s in d.Sections)
        {
            if (!SectionKeyRx().IsMatch(s.Key)) return FormResult.Fail("sections", $"Section key \"{s.Key}\": lower-case letters, digits, underscore.");
            if (s.Points.Count == 0) return FormResult.Fail("sections", $"Section \"{s.Title}\" has no check points.");
            foreach (var p in s.Points)
            {
                if (p.Frequency is not (Frequencies.Daily or Frequencies.Weekly or Frequencies.Monthly)) return FormResult.Fail("sections", $"{p.Name}: frequency is daily, weekly or monthly.");
                if (p.InputType is not (PointTypes.Check or PointTypes.Number)) return FormResult.Fail("sections", $"{p.Name}: answer is ✓/✗ or a number.");
                if (p.InputType == PointTypes.Number && p.MinValue is { } lo && p.MaxValue is { } hi && lo > hi) return FormResult.Fail("sections", $"{p.Name}: minimum is above maximum.");
            }
        }
        var fields = d.Fields ?? Array.Empty<FieldDefInput>();
        if (fields.Select(f => f.Key).Distinct().Count() != fields.Count) return FormResult.Fail("fields", "Each field needs its own key.");
        foreach (var f in fields)
        {
            if (!FieldKeyRx().IsMatch(f.Key)) return FormResult.Fail("fields", $"Field key \"{f.Key}\": lower-case letters, digits, underscore.");
            if (!FieldTypes.All.Contains(f.FieldType)) return FormResult.Fail("fields", $"{f.Label}: unknown field type.");
            if (f.FieldType == FieldTypes.Select && (f.Options is null || f.Options.Count(o => o.Trim().Length > 0) < 2)) return FormResult.Fail("fields", $"{f.Label}: give at least two choices.");
            if (f.Placement is not (null or "header" or "footer")) return FormResult.Fail("fields", $"{f.Label}: placement is header or footer.");
            if (f.Options?.Any(o => o.Length > 100) == true) return FormResult.Fail("fields", $"{f.Label}: a choice is longer than 100 characters.");
        }

        v.DocCode = d.DocCode.Trim(); v.Wef = d.Wef; v.Title = d.Title.Trim(); v.Name = d.Name.Trim(); v.PrintedDepartment = d.PrintedDepartment.Trim();
        v.DefaultItem = Opt(d.DefaultItem); v.DefaultMachine = Opt(d.DefaultMachine); v.ShiftBased = d.ShiftBased; v.SymbolMode = d.SymbolMode;
        v.RequiresCheckedBy = d.RequiresCheckedBy; v.CheckedByLabel = Opt(d.CheckedByLabel); v.HasProduction = d.HasProduction; v.HasE1Sign = d.HasE1Sign;
        v.HasLineIncharge = d.HasLineIncharge; v.MachineNoSeparate = d.MachineNoSeparate; v.HideItem = d.HideItem; v.ItemRow = d.ItemRow;
        v.PrintLayout = d.PrintLayout; v.ChangeNote = Opt(d.ChangeNote);
        if (d.Spec is { } spec)
            v.Spec = new TemplateSpec { TemplateVersionId = v.Id, Label = spec.Label.Trim(), Nominal = spec.Nominal, PlusTolerance = spec.Plus, MinusTolerance = spec.Minus,
                ScaleMin = spec.ScaleMin, ScaleMax = spec.ScaleMax, Step = spec.Step, Unit = spec.Unit.Trim() };
        foreach (var (s, si) in d.Sections.Select((s, i) => (s, i)))
        {
            var sec = new TemplateSection { TemplateVersionId = v.Id, Key = s.Key, Title = s.Title.Trim(), RoleLabel = s.RoleLabel?.Trim() ?? "", IsOptional = s.IsOptional, SortOrder = si + 1 };
            sec.Points.AddRange(s.Points.Select((p, pi) => new TemplatePoint
            {
                SectionId = sec.Id, Name = p.Name.Trim(), LocalName = Opt(p.LocalName), Frequency = p.Frequency, InputType = p.InputType, Unit = Opt(p.Unit),
                MinValue = p.InputType == PointTypes.Number ? p.MinValue : null, MaxValue = p.InputType == PointTypes.Number ? p.MaxValue : null, SortOrder = pi + 1,
            }));
            v.Sections.Add(sec);
        }
        v.Fields.AddRange(fields.Select((f, i) => new TemplateField
        {
            TemplateVersionId = v.Id, Key = f.Key, Label = f.Label.Trim(), FieldType = f.FieldType, IsRequired = f.IsRequired,
            Options = f.FieldType == FieldTypes.Select ? f.Options!.Select(o => o.Trim()).Where(o => o.Length > 0).Distinct().ToList() : new(),
            Unit = Opt(f.Unit), MinValue = f.FieldType == FieldTypes.Number ? f.MinValue : null, MaxValue = f.FieldType == FieldTypes.Number ? f.MaxValue : null,
            Placement = f.Placement ?? "header", SortOrder = i + 1,
        }));
        v.Notes.AddRange((d.Notes ?? Array.Empty<string>()).Where(n => n.Trim().Length > 0).Select((n, i) => new TemplateNote { TemplateVersionId = v.Id, Text = n.Trim()[..Math.Min(500, n.Trim().Length)], SortOrder = i + 1 }));
        v.SignoffRoles.AddRange((d.Signoff ?? Array.Empty<string>()).Where(n => n.Trim().Length > 0).Select((r, i) => new TemplateSignoffRole { TemplateVersionId = v.Id, RoleLabel = r.Trim()[..Math.Min(60, r.Trim().Length)], SortOrder = i + 1 }));
        return null;
    }
}
