using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.CheckSheets.Data;
using PlantDigitalization.Modules.CheckSheets.Domain;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.CheckSheets.Services;

// ------------------------------------------------------------------------------------------- inputs

public sealed record ResponseInput(
    Guid PointId,
    [property: StringLength(4)] string? Role,
    [property: Required, StringLength(4)] string Result,
    [property: StringLength(40)] string? Value,
    [property: StringLength(250)] string? Remark,
    [property: StringLength(200)] string? Reason,
    [property: StringLength(250)] string? ReasonDetail);

public sealed record ReadingInput(
    [property: Required, StringLength(8)] string Status,
    decimal? Value,
    [property: StringLength(200)] string? Reason,
    [property: StringLength(500)] string? Remark);

public sealed record SliderInput(
    TimeOnly Time,
    [property: Required, StringLength(100)] string From,
    [property: Required, StringLength(100)] string To,
    [property: Required, StringLength(100)] string Operator,
    [property: Required, StringLength(100)] string LineIncharge,
    [property: StringLength(100)] string? Sign);

public sealed record BreakdownInput(
    TimeOnly? StopTime,
    [property: Required, StringLength(1000)] string Description,
    [property: Range(0, 100_000)] int Minutes,
    [property: StringLength(300)] string? SpareParts,
    [property: StringLength(1000)] string? CorrectiveAction,
    [property: StringLength(300)] string? LogRemarks,
    [property: StringLength(100)] string? DoneBy,
    [property: StringLength(100)] string? VerifiedBy,
    [property: StringLength(20)] string? Loto,
    [property: StringLength(40)] string? Quality,
    IReadOnlyList<string> Categories);

public sealed record WasteInput(Guid CategoryId, [property: Range(0, 10_000_000)] decimal Quantity);

/// <summary>The answer to one extra field of the form (see <see cref="TemplateField"/>).</summary>
public sealed record FieldInput(Guid FieldId, [property: StringLength(500)] string? Value);

public sealed record SubmissionInput(
    Guid TemplateId,
    DateOnly Date,
    [property: StringLength(4)] string? Shift,
    [property: StringLength(40)] string? Item,
    Guid? MachineId,
    [property: StringLength(20)] string? MachineNo,
    [property: StringLength(100)] string? CheckedBy,
    [property: StringLength(100)] string? Engineer,
    [property: StringLength(100)] string? E1Sign,
    [property: StringLength(100)] string? LineIncharge,
    [property: Range(0, 1_000_000)] decimal? Production,
    [property: StringLength(2000)] string? Remarks,
    IReadOnlyList<ResponseInput>? Responses,
    [property: MaxLength(10)] IReadOnlyList<ReadingInput>? Readings,
    SliderInput? Slider,
    BreakdownInput? Breakdown,
    IReadOnlyList<WasteInput>? Waste,
    /// <summary>The version the form was opened on; a newer published version makes the client reload.</summary>
    Guid? TemplateVersionId = null,
    [property: MaxLength(100)] IReadOnlyList<FieldInput>? Fields = null);

public sealed record DecisionInput([property: StringLength(1000)] string? Remark);

public sealed record BulkApproveInput([property: Required, MaxLength(500)] IReadOnlyList<Guid> Ids);

/// <summary>Either the stored submission, or the first problem in plain words (with the field it belongs to).</summary>
public sealed record SaveResult(Submission? Submission, string? Field, string? Error)
{
    public static SaveResult Fail(string field, string error) => new(null, field, error);
}

/// <summary>
/// Validates and stores the five kinds of check-sheet submission exactly as the approved portal does, and runs the
/// approval workflow: operator submits → pending with their approver → approved, or sent back with a remark → resubmitted.
/// </summary>
public sealed class SubmissionService(CheckSheetsDbContext db, IAuditWriter audit, IOrganisationDirectory org, TimeProvider clock, CheckSheetNotifier notify)
{
    private const decimal Eps = 0.000001m;

    public async Task<SaveResult> CreateAsync(CheckSheetUser user, SubmissionInput input, CancellationToken ct)
    {
        var t = await db.TemplateVersions.AsNoTracking().Include(x => x.Template).Include(x => x.Spec).Include(x => x.Fields)
            .Include(x => x.Sections).ThenInclude(s => s.Points).AsSplitQuery()
            .FirstOrDefaultAsync(x => x.TemplateId == input.TemplateId && x.Status == VersionStatuses.Published && x.Template!.IsActive, ct);
        if (t is null || !user.TemplateIds.Contains(t.TemplateId)) return SaveResult.Fail("templateId", "That check sheet is not mapped to you. Ask your admin.");
        if (input.TemplateVersionId is { } vid && vid != t.Id)
            return SaveResult.Fail("templateVersionId", "This check sheet was updated by the admin. Reload the page and fill it again.");
        var kind = t.Template!.FormKind;

        var plant = await org.FindPlantAsync(user.PlantId, ct);
        var tz = plant?.ResolveTimeZone() ?? TimeZoneInfo.Utc;
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, tz));
        if (input.Date > today) return SaveResult.Fail("date", "The date cannot be in the future.");
        var operatorOnly = !user.Can(CheckSheetPermissions.Approve) && !user.Can(CheckSheetPermissions.Settings);
        if (operatorOnly && kind is FormKinds.Grid or FormKinds.FiveS && input.Date != today)
            return SaveResult.Fail("date", "Operators log check sheets for today.");

        string? shift = null;
        if (t.ShiftBased || kind == FormKinds.Waste)
        {
            shift = input.Shift?.Trim();
            if (string.IsNullOrEmpty(shift) || !await db.Shifts.AnyAsync(s => s.PlantId == user.PlantId && s.Code == shift, ct))
                return SaveResult.Fail("shift", "Select the shift.");
            if (user.ShiftCode is { } assigned && assigned != shift) return SaveResult.Fail("shift", $"You are assigned to the {assigned}-shift.");
        }

        Machine? machine = null;
        if (input.MachineId is { } mid)
        {
            machine = await db.Machines.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mid && m.PlantId == user.PlantId && m.IsActive, ct);
            if (machine is null) return SaveResult.Fail("machineId", "Select a machine from the list.");
        }

        var s = new Submission
        {
            PlantId = user.PlantId, DepartmentId = user.Department?.Id, TemplateId = t.TemplateId, TemplateVersionId = t.Id, FormKind = kind, EntryDate = input.Date, ShiftCode = shift,
            ItemCode = Clean(input.Item), MachineId = machine?.Id, MachineText = machine?.Code, MachineNo = Clean(input.MachineNo) ?? (t.MachineNoSeparate ? machine?.SerialNo : null),
            Remarks = Clean(input.Remarks), FilledAtUtc = now, CreatedBy = user.UserId, SubmittedByName = user.Name,
            ApproverUserId = user.ApproverUserId, ApproverName = user.ApproverName, Status = ApprovalStatuses.Pending, CreatedUtc = now, UpdatedUtc = now,
        };

        var error = kind switch
        {
            FormKinds.Grid or FormKinds.FiveS => FillGrid(t, s, input, machine),
            FormKinds.Slider => FillSlider(t, s, input, machine),
            FormKinds.Breakdown => await FillBreakdownAsync(s, input, machine, ct),
            FormKinds.Waste => await FillWasteAsync(s, input, ct),
            _ => ("templateId", "Unknown form."),
        };
        if (error is { } e) return SaveResult.Fail(e.Field, e.Message);
        if (FillFields(t, s, input) is { } fe) return SaveResult.Fail(fe.Field, fe.Message);

        if (kind is FormKinds.Grid or FormKinds.FiveS or FormKinds.Slider)
        {
            var reasons = await db.Reasons.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct);
            foreach (var r in s.Responses.Where(r => r.Result == CheckResults.NotOk))
            {
                var reason = reasons.FirstOrDefault(x => x.Kind == ReasonKinds.NotOk && x.Text == r.Reason);
                if (reason is null) return SaveResult.Fail("responses", $"Select the reason for ✗ — {r.PointName}");
                if (reason.RequiresDetail && string.IsNullOrWhiteSpace(r.ReasonDetail)) return SaveResult.Fail("responses", $"Write the details for ✗ — {r.PointName}");
            }
            foreach (var r in s.Readings.Where(r => r.Status != ReadingStatuses.Ok))
                if (!reasons.Any(x => x.Kind == ReasonKinds.OutOfStandard && x.Text == r.Reason))
                    return SaveResult.Fail("readings", $"Sample {r.SampleNo}: select the reason for the out-of-standard value.");
        }

        s.History.Add(new SubmissionHistory { Action = HistoryActions.Submitted, ByUserId = user.UserId, ByName = user.Name, AtUtc = now });
        db.Submissions.Add(s);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.submission.created", "submission", s.Id.ToString(), s.PlantId,
            new { s.RecordNo, template = t.DocCode, s.EntryDate, s.ShiftCode, machine = s.MachineText, nok = s.Responses.Count(r => r.Result == CheckResults.NotOk),
                outOfStandard = s.Readings.Count(r => r.Status != ReadingStatuses.Ok), approver = s.ApproverName }, ct);
        await notify.SubmittedAsync(s, resubmitted: false, ct);
        return new SaveResult(s, null, null);
    }

    // ------------------------------------------------------------------------------- kinds

    /// <summary>The form's extra fields: required ones answered, numbers within limits, choices from the list.</summary>
    private static (string Field, string Message)? FillFields(TemplateVersion t, Submission s, SubmissionInput input)
    {
        var given = (input.Fields ?? Array.Empty<FieldInput>()).GroupBy(f => f.FieldId).ToDictionary(g => g.Key, g => g.Last().Value?.Trim() ?? "");
        foreach (var f in t.Fields.OrderBy(f => f.SortOrder))
        {
            var v = given.GetValueOrDefault(f.Id, "");
            if (v.Length == 0)
            {
                if (f.IsRequired) return ("fields", $"Enter {f.Label.TrimEnd('.')}.");
                continue;
            }
            decimal? number = null;
            switch (f.FieldType)
            {
                case FieldTypes.Number:
                    if (!decimal.TryParse(v, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var n))
                        return ("fields", $"{f.Label}: enter a number.");
                    if ((f.MinValue is { } min && n < min) || (f.MaxValue is { } max && n > max))
                        return ("fields", $"{f.Label}: must be between {f.MinValue} and {f.MaxValue}{(f.Unit is null ? "" : " " + f.Unit)}.");
                    number = n;
                    break;
                case FieldTypes.Date when !DateOnly.TryParseExact(v, "yyyy-MM-dd", out _):
                    return ("fields", $"{f.Label}: enter a date.");
                case FieldTypes.Time when !TimeOnly.TryParseExact(v, "HH:mm", out _):
                    return ("fields", $"{f.Label}: enter a time.");
                case FieldTypes.Select when !f.Options.Contains(v):
                    return ("fields", $"{f.Label}: choose from the list.");
            }
            s.FieldValues.Add(new SubmissionFieldValue { SubmissionId = s.Id, FieldId = f.Id, FieldKey = f.Key, Label = f.Label, Value = v, NumberValue = number });
        }
        return null;
    }

    private static (string Field, string Message)? FillGrid(TemplateVersion t, Submission s, SubmissionInput input, Machine? machine)
    {
        if (!t.HideItem && machine is null) return ("machineId", "Select the machine (M/C).");
        if (t.RequiresCheckedBy && string.IsNullOrWhiteSpace(input.CheckedBy)) return ("checkedBy", $"Enter \"{t.CheckedByLabel ?? "Checked By"}\" name.");
        if (!t.RequiresCheckedBy && t.HasE1Sign && string.IsNullOrWhiteSpace(input.E1Sign)) return ("e1Sign", "Enter Sign (E1 & Above) name.");
        if (t.HasLineIncharge && string.IsNullOrWhiteSpace(input.LineIncharge)) return ("lineIncharge", "Enter Line Incharge name.");

        s.CheckedBy = Clean(input.CheckedBy);
        s.E1Sign = t.HasE1Sign ? Clean(input.E1Sign) : null;
        s.LineIncharge = t.HasLineIncharge ? Clean(input.LineIncharge) : null;
        s.Production = t.HasProduction ? input.Production : null;
        if (t.HideItem) { s.ItemCode = null; s.MachineId = null; s.MachineText = null; }

        // measured values
        if (t.Spec is { } sp)
        {
            var list = input.Readings ?? Array.Empty<ReadingInput>();
            if (list.Count == 0) return ("readings", $"Select at least one measured value for {sp.Label.ToLowerInvariant()}.");
            for (var i = 0; i < list.Count; i++)
            {
                var r = list[i];
                var n = $"Sample {i + 1}";
                if (r.Value is not { } v) return ("readings", $"{n}: enter the actual measured value.");
                switch (r.Status)
                {
                    case ReadingStatuses.Ok:
                        if (v < sp.Min - Eps || v > sp.Max + Eps) return ("readings", $"{n}: {v} mm is outside the standard; choose Above or Below standard.");
                        break;
                    case ReadingStatuses.Above when !(v > sp.Max + Eps):
                        return ("readings", $"{n}: value must be above {sp.Max:0.00} mm for \"Above standard\".");
                    case ReadingStatuses.Below when !(v < sp.Min - Eps):
                        return ("readings", $"{n}: value must be below {sp.Min:0.00} mm for \"Below standard\".");
                    case ReadingStatuses.Above or ReadingStatuses.Below:
                        if (string.IsNullOrWhiteSpace(r.Reason)) return ("readings", $"{n}: select the reason for the out-of-standard value.");
                        if (string.IsNullOrWhiteSpace(r.Remark)) return ("readings", $"{n}: enter remarks — mandatory for out-of-standard values.");
                        break;
                    default:
                        return ("readings", $"{n}: unknown status.");
                }
                s.Readings.Add(new SubmissionReading
                {
                    SampleNo = i + 1, Value = v, Status = r.Status,
                    Reason = r.Status == ReadingStatuses.Ok ? null : Clean(r.Reason), Remark = r.Status == ReadingStatuses.Ok ? null : Clean(r.Remark),
                });
            }
        }

        // every check point of the sheet must be answered (optional sections may say "not checked")
        var given = (input.Responses ?? Array.Empty<ResponseInput>()).GroupBy(r => r.PointId).ToDictionary(g => g.Key, g => g.Last());
        var order = 0;
        foreach (var sec in t.Sections.OrderBy(x => x.SortOrder))
            foreach (var p in sec.Points.Where(p => p.IsActive).OrderBy(p => p.SortOrder))
            {
                given.TryGetValue(p.Id, out var r);
                string result;
                string? value = null;
                if (p.InputType == PointTypes.Number)
                {
                    value = r?.Value?.Trim();
                    if (string.IsNullOrEmpty(value)) result = CheckResults.NotChecked;
                    else if (!decimal.TryParse(value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var nv))
                        return ("responses", $"{p.Name}: enter a number.");
                    else result = (p.MinValue is null || nv >= p.MinValue) && (p.MaxValue is null || nv <= p.MaxValue) ? CheckResults.Ok : CheckResults.NotOk;
                }
                else
                {
                    result = r?.Result ?? "";
                    if (result is not (CheckResults.Ok or CheckResults.NotOk or CheckResults.NotChecked)) return ("responses", $"Tick ✓ or ✗ for — {p.Name}");
                    if (result == CheckResults.NotChecked && !sec.IsOptional) return ("responses", $"Tick ✓ or ✗ for — {p.Name}");
                }
                s.Responses.Add(new SubmissionResponse
                {
                    PointId = p.Id, SectionKey = sec.Key, SectionTitle = sec.Title, PointName = p.Name, Frequency = p.Frequency, InputType = p.InputType,
                    Result = result, Value = value, Remark = Clean(r?.Remark),
                    Reason = result == CheckResults.NotOk ? Clean(r?.Reason) : null, ReasonDetail = result == CheckResults.NotOk ? Clean(r?.ReasonDetail) : null,
                    SortOrder = ++order,
                });
            }

        if (t.Sections.Any(x => x.Key == "engg") && t.RequiresCheckedBy && s.Responses.Any(r => r.SectionKey == "engg" && r.Result != CheckResults.NotChecked))
        {
            if (string.IsNullOrWhiteSpace(input.Engineer)) return ("engineer", "Enter the Engineer name for the engineering check points.");
            s.EngineerName = Clean(input.Engineer);
        }
        else s.EngineerName = Clean(input.Engineer);
        return null;
    }

    private static (string Field, string Message)? FillSlider(TemplateVersion t, Submission s, SubmissionInput input, Machine? machine)
    {
        var d = input.Slider;
        if (d is null || machine is null || string.IsNullOrWhiteSpace(d.From) || string.IsNullOrWhiteSpace(d.To))
            return ("slider", "Fill Date, Time, M/c No. and Slider From / To.");
        if (string.IsNullOrWhiteSpace(d.Operator) || string.IsNullOrWhiteSpace(d.LineIncharge)) return ("slider", "Enter both Operator and Line Incharge names.");
        s.Slider = new SliderDetail
        {
            SubmissionId = s.Id, ChangeTime = d.Time, SliderFrom = d.From.Trim(), SliderTo = d.To.Trim(),
            OperatorName = d.Operator.Trim(), LineInchargeName = d.LineIncharge.Trim(), SignName = Clean(d.Sign),
        };
        s.CheckedBy = s.Slider.OperatorName;
        s.LineIncharge = s.Slider.LineInchargeName;

        var given = (input.Responses ?? Array.Empty<ResponseInput>()).ToLookup(r => (r.PointId, r.Role ?? ""));
        var order = 0;
        foreach (var sec in t.Sections.OrderBy(x => x.SortOrder))
            foreach (var p in sec.Points.Where(p => p.IsActive).OrderBy(p => p.SortOrder))
                foreach (var role in new[] { "op", "li" })
                {
                    var r = given[(p.Id, role)].LastOrDefault();
                    var result = r?.Result ?? "";
                    if (result is not (CheckResults.Ok or CheckResults.NotOk))
                        return ("responses", $"Tick ✓ or ✗ ({(role == "op" ? "Operator" : "Line Incharge")}) for — {p.Name}");
                    s.Responses.Add(new SubmissionResponse
                    {
                        PointId = p.Id, SectionKey = sec.Key, SectionTitle = sec.Title, PointName = p.Name, Role = role, Result = result,
                        Reason = result == CheckResults.NotOk ? Clean(r!.Reason) : null, ReasonDetail = result == CheckResults.NotOk ? Clean(r!.ReasonDetail) : null,
                        SortOrder = ++order,
                    });
                }
        return null;
    }

    private async Task<(string Field, string Message)?> FillBreakdownAsync(Submission s, SubmissionInput input, Machine? machine, CancellationToken ct)
    {
        var d = input.Breakdown;
        if (d is null || machine is null || string.IsNullOrWhiteSpace(d.Description)) return ("breakdown", "Fill M/C Name & No., Date and Description.");
        var cats = (d.Categories ?? Array.Empty<string>()).Distinct().ToList();
        if (cats.Count == 0) return ("breakdown", "Select at least one Category of Problem.");
        var known = await db.BreakdownCategories.Select(c => c.Code).ToListAsync(ct);
        if (cats.Any(c => !known.Contains(c))) return ("breakdown", "Unknown category of problem.");
        s.Breakdown = new BreakdownDetail
        {
            SubmissionId = s.Id, StopTime = d.StopTime, Description = d.Description.Trim(), MinutesLost = d.Minutes, BreakdownType = BreakdownTypes.Of(d.Minutes),
            SpareParts = Clean(d.SpareParts), CorrectiveAction = Clean(d.CorrectiveAction), LogRemarks = Clean(d.LogRemarks), DoneBy = Clean(d.DoneBy),
            VerifiedBy = Clean(d.VerifiedBy), Loto = Clean(d.Loto), QualityAfterRepair = Clean(d.Quality),
        };
        s.Breakdown.Problems.AddRange(cats.Select(c => new BreakdownProblem { SubmissionId = s.Id, CategoryCode = c }));
        s.CheckedBy = s.Breakdown.DoneBy;
        return null;
    }

    private async Task<(string Field, string Message)?> FillWasteAsync(Submission s, SubmissionInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Item)) return ("item", "Fill Date and Item.");
        if (string.IsNullOrWhiteSpace(input.CheckedBy)) return ("checkedBy", "Enter Sign name.");
        var cats = await db.WasteCategories.AsNoTracking().Where(c => c.IsActive).Select(c => c.Id).ToListAsync(ct);
        foreach (var w in input.Waste ?? Array.Empty<WasteInput>())
        {
            if (!cats.Contains(w.CategoryId)) return ("waste", "Unknown waste category.");
            if (w.Quantity < 0) return ("waste", "Quantities cannot be negative.");
            if (w.Quantity > 0) s.WasteQuantities.Add(new WasteQuantity { SubmissionId = s.Id, WasteCategoryId = w.CategoryId, Quantity = w.Quantity });
        }
        s.CheckedBy = input.CheckedBy.Trim();
        return null;
    }

    // ------------------------------------------------------------------------------- approval workflow

    /// <summary>The submissions this user may decide: their team's (they are the approver), or every team's for admins.</summary>
    public IQueryable<Submission> Decidable(CheckSheetUser user) =>
        db.Submissions.Where(s => s.PlantId == user.PlantId && (user.SeesAllTeams || s.ApproverUserId == user.UserId));

    public async Task<string?> DecideAsync(CheckSheetUser user, Guid id, bool approve, string? remark, CancellationToken ct)
    {
        var s = await Decidable(user).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return "not-found";
        var check = ApprovalGuard.Check(s.CreatedBy, user.UserId, s.Status, new[] { ApprovalStatuses.Pending });
        if (check != ApprovalGuard.Outcome.Allowed) return ApprovalGuard.Message(check);
        if (!approve && string.IsNullOrWhiteSpace(remark)) return "Add a remark so the operator knows what to fix.";

        var now = clock.GetUtcNow().UtcDateTime;
        var from = s.Status;
        s.Status = approve ? ApprovalStatuses.Approved : ApprovalStatuses.Rejected;
        s.DecidedBy = user.UserId;
        s.DecidedByName = user.Name;
        s.DecidedUtc = now;
        s.DecisionRemark = Clean(remark);
        s.UpdatedUtc = now;
        db.History.Add(new SubmissionHistory { SubmissionId = s.Id, Action = approve ? HistoryActions.Approved : HistoryActions.Rejected, ByUserId = user.UserId, ByName = user.Name, AtUtc = now, Remark = s.DecisionRemark });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return "Someone else decided this in the meantime."; }
        await ApprovalGuard.RecordAsync(audit, CheckSheetsModule.Key, "submission", s.Id.ToString(), s.PlantId, from, s.Status, s.DecisionRemark, ct);
        await notify.DecidedAsync(s, ct);
        return null;
    }

    public async Task<string?> ResubmitAsync(CheckSheetUser user, Guid id, CancellationToken ct)
    {
        var s = await db.Submissions.FirstOrDefaultAsync(x => x.Id == id && x.PlantId == user.PlantId && x.CreatedBy == user.UserId, ct);
        if (s is null) return "not-found";
        if (s.Status != ApprovalStatuses.Rejected) return "Only a sheet that was sent back can be resubmitted.";
        var now = clock.GetUtcNow().UtcDateTime;
        s.Status = ApprovalStatuses.Pending;
        s.DecidedBy = null; s.DecidedByName = null; s.DecidedUtc = null;
        s.UpdatedUtc = now;
        db.History.Add(new SubmissionHistory { SubmissionId = s.Id, Action = HistoryActions.Resubmitted, ByUserId = user.UserId, ByName = user.Name, AtUtc = now });
        await db.SaveChangesAsync(ct);
        await ApprovalGuard.RecordAsync(audit, CheckSheetsModule.Key, "submission", s.Id.ToString(), s.PlantId, ApprovalStatuses.Rejected, ApprovalStatuses.Pending, "resubmitted", ct);
        await notify.SubmittedAsync(s, resubmitted: true, ct);
        return null;
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}
