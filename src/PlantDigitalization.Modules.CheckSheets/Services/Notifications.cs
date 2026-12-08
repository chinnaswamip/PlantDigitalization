using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.CheckSheets.Data;
using PlantDigitalization.Modules.CheckSheets.Domain;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.CheckSheets.Services;

public static class EmailKinds
{
    public const string Submitted = "submitted";
    public const string Resubmitted = "resubmitted";
    public const string SentBack = "sent_back";
    public const string Approved = "approved";
    public const string Reminder = "reminder";
    public const string Test = "test";
}

/// <summary>
/// The Check Sheets emails. Every method swallows and logs its own failures: an email problem never stops a sheet
/// from being saved or decided. Who gets what follows the plant's <see cref="NotificationSettings"/>, and a user
/// whose profile says <see cref="UserProfile.ReceiveEmails"/> = false, or who has no address, gets nothing.
/// </summary>
public sealed class CheckSheetNotifier(
    CheckSheetsDbContext db, IEmailQueue email, IUserDirectory users, IOrganisationDirectory org, IBrandingProvider brand,
    ILogger<CheckSheetNotifier> log)
{
    public async Task<NotificationSettings> SettingsAsync(Guid plantId, CancellationToken ct) =>
        await db.NotificationSettings.AsNoTracking().FirstOrDefaultAsync(x => x.PlantId == plantId, ct) ?? new NotificationSettings { PlantId = plantId };

    /// <summary>To the approver: a sheet was submitted (or resubmitted after correction).</summary>
    public Task SubmittedAsync(Submission s, bool resubmitted, CancellationToken ct) => Safe(async () =>
    {
        if (s.ApproverUserId is not { } approver || !(await SettingsAsync(s.PlantId, ct)).OnSubmitted) return;
        var to = await AddressAsync(approver, s.PlantId, ct);
        if (to is null) return;
        var (sheet, facts) = await FactsAsync(s, ct);
        var verb = resubmitted ? "resubmitted" : "submitted";
        var (html, text) = EmailLayout.Build(brand.Current, $"{sheet.DocCode} {verb} — waiting for your approval",
            $"{s.SubmittedByName} {verb} a check sheet that needs your approval.", facts,
            buttonText: "Open in approval inbox", buttonUrl: email.Link($"checksheets/approvals?record={s.Id}"));
        await email.QueueAsync(new EmailMessage(new[] { to }, $"[Check Sheets] {sheet.DocCode} {verb} by {s.SubmittedByName} — approval needed",
            html, text, CheckSheetsModule.Key, resubmitted ? EmailKinds.Resubmitted : EmailKinds.Submitted, s.PlantId, s.Id.ToString()), ct);
    }, "submitted", s.Id);

    /// <summary>To the operator: their sheet was approved, or sent back with the approver's remark.</summary>
    public Task DecidedAsync(Submission s, CancellationToken ct) => Safe(async () =>
    {
        var settings = await SettingsAsync(s.PlantId, ct);
        var approved = s.Status == ApprovalStatuses.Approved;
        if (approved ? !settings.OnApproved : !settings.OnSentBack) return;
        var to = await AddressAsync(s.CreatedBy, s.PlantId, ct);
        if (to is null) return;
        var (sheet, facts) = await FactsAsync(s, ct);
        var (html, text) = approved
            ? EmailLayout.Build(brand.Current, $"{sheet.DocCode} approved", $"{s.DecidedByName} approved your check sheet.", facts,
                buttonText: "Open My Submissions", buttonUrl: email.Link($"checksheets/my-submissions?record={s.Id}"))
            : EmailLayout.Build(brand.Current, $"{sheet.DocCode} sent back for correction",
                $"{s.DecidedByName} sent your check sheet back. Correct it and resubmit it from My Submissions.", facts,
                note: "Remark: " + s.DecisionRemark, buttonText: "Open My Submissions", buttonUrl: email.Link($"checksheets/my-submissions?record={s.Id}"));
        await email.QueueAsync(new EmailMessage(new[] { to },
            approved ? $"[Check Sheets] {sheet.DocCode} approved by {s.DecidedByName}" : $"[Check Sheets] {sheet.DocCode} sent back by {s.DecidedByName}",
            html, text, CheckSheetsModule.Key, approved ? EmailKinds.Approved : EmailKinds.SentBack, s.PlantId, s.Id.ToString()), ct);
    }, "decided", s.Id);

    /// <summary>One email to one approver listing the sheets waiting longer than the plant's limit.</summary>
    public async Task<bool> ReminderAsync(Guid approverId, Guid plantId, IReadOnlyList<Submission> waiting, DateTime nowUtc, CancellationToken ct)
    {
        var sent = false;
        await Safe(async () =>
        {
            var to = await AddressAsync(approverId, plantId, ct);
            if (to is null || waiting.Count == 0) return;
            var versions = await VersionNamesAsync(waiting.Select(w => w.TemplateVersionId).Distinct().ToList(), ct);
            var facts = waiting.OrderBy(w => w.CreatedUtc).Take(25).Select(w => (
                $"CS-{w.RecordNo:000000} · {versions.GetValueOrDefault(w.TemplateVersionId)?.DocCode}",
                $"{w.EntryDate:dd-MM-yyyy} · {w.SubmittedByName} · waiting {Math.Max(1, (int)(nowUtc - w.UpdatedUtc).TotalHours)} h")).ToList();
            var more = waiting.Count > facts.Count ? $"… and {waiting.Count - facts.Count} more in the approval inbox." : null;
            var (html, text) = EmailLayout.Build(brand.Current, $"{waiting.Count} check sheet{(waiting.Count == 1 ? "" : "s")} waiting for your approval",
                "These check sheets were submitted to you and are still waiting for a decision.", facts, more,
                "Open approval inbox", email.Link("checksheets/approvals"));
            await email.QueueAsync(new EmailMessage(new[] { to }, $"[Check Sheets] Reminder: {waiting.Count} check sheet{(waiting.Count == 1 ? "" : "s")} waiting for your approval",
                html, text, CheckSheetsModule.Key, EmailKinds.Reminder, plantId), ct);
            sent = true;
        }, "reminder", approverId);
        return sent;
    }

    /// <summary>A test email to one address (Admin Settings).</summary>
    public async Task<Guid> TestAsync(string to, string requestedBy, Guid plantId, CancellationToken ct)
    {
        var plant = await org.FindPlantAsync(plantId, ct);
        var (html, text) = EmailLayout.Build(brand.Current, "Test email from Check Sheets",
            $"{requestedBy} sent this test from Admin Settings. If you can read it, Check Sheets emails reach this address.",
            new[] { ("Plant", plant?.Name ?? "—"), ("Sent", DateTime.UtcNow.ToString("dd-MM-yyyy HH:mm 'UTC'", CultureInfo.InvariantCulture)) });
        return await email.QueueAsync(new EmailMessage(new[] { to }, "[Check Sheets] Test email", html, text, CheckSheetsModule.Key, EmailKinds.Test, plantId), ct);
    }

    // ------------------------------------------------------------------------------------------------

    private async Task<string?> AddressAsync(Guid userId, Guid plantId, CancellationToken ct)
    {
        if (await db.UserProfiles.AsNoTracking().AnyAsync(p => p.UserId == userId && p.PlantId == plantId && !p.ReceiveEmails, ct)) return null;
        var u = (await users.FindAsync(new[] { userId }, ct)).FirstOrDefault();
        return u is { IsActive: true, Email: { Length: > 3 } e } ? e : null;
    }

    private async Task<Dictionary<Guid, TemplateVersion>> VersionNamesAsync(List<Guid> ids, CancellationToken ct) =>
        await db.TemplateVersions.AsNoTracking().Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);

    private async Task<(TemplateVersion Sheet, List<(string, string)> Facts)> FactsAsync(Submission s, CancellationToken ct)
    {
        var v = await db.TemplateVersions.AsNoTracking().FirstAsync(x => x.Id == s.TemplateVersionId, ct);
        var plant = await org.FindPlantAsync(s.PlantId, ct);
        var nok = await db.Responses.AsNoTracking().Where(r => r.SubmissionId == s.Id && r.Result == CheckResults.NotOk).Select(r => r.PointName).Distinct().CountAsync(ct);
        var oos = await db.Readings.AsNoTracking().CountAsync(r => r.SubmissionId == s.Id && r.Status != ReadingStatuses.Ok, ct);
        var facts = new List<(string, string)>
        {
            ("Record", $"CS-{s.RecordNo:000000}"),
            ("Check sheet", $"{v.DocCode} — {v.Name}"),
            ("Date", s.EntryDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) + (s.ShiftCode is null ? "" : $" · {s.ShiftCode}-shift")),
        };
        if (s.MachineText is { } mc) facts.Add(("M/C", mc));
        facts.Add(("Submitted by", s.SubmittedByName));
        if (s.FormKind is FormKinds.Grid or FormKinds.FiveS or FormKinds.Slider)
            facts.Add(("Result", nok + oos == 0 ? "All OK" : $"{nok} not OK" + (oos > 0 ? $" · {oos} reading(s) out of standard" : "")));
        if (plant is not null) facts.Add(("Plant", plant.Name));
        return (v, facts);
    }

    private async Task Safe(Func<Task> work, string what, Guid id)
    {
        try { await work(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Check Sheets email ({What}) for {Id} could not be queued", what, id); }
    }
}

/// <summary>
/// The daily reminder: once a day per plant, at the plant's reminder time (plant local), each approver gets one email
/// listing their sheets pending longer than the plant's limit. The day is claimed with a conditional update, so two
/// servers never both send it.
/// </summary>
public sealed class ReminderJob(CheckSheetsDbContext db, CheckSheetNotifier notifier, IOrganisationDirectory org)
{
    public async Task<int> RunAsync(DateTime nowUtc, CancellationToken ct)
    {
        var sent = 0;
        var plants = await db.Submissions.AsNoTracking().Where(s => s.Status == ApprovalStatuses.Pending && s.ApproverUserId != null)
            .Select(s => s.PlantId).Distinct().ToListAsync(ct);
        foreach (var plantId in plants)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO checksheets.notification_settings (plant_id, on_submitted, on_sent_back, on_approved, reminder_enabled, reminder_after_hours, reminder_time, updated_utc) VALUES ({plantId}, true, true, false, true, 24, {new TimeOnly(9, 0)}, {nowUtc}) ON CONFLICT (plant_id) DO NOTHING", ct);
            var settings = await db.NotificationSettings.AsNoTracking().FirstAsync(x => x.PlantId == plantId, ct);
            if (!settings.ReminderEnabled) continue;

            var tz = (await org.FindPlantAsync(plantId, ct))?.ResolveTimeZone() ?? TimeZoneInfo.Utc;
            var local = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, tz);
            var today = DateOnly.FromDateTime(local);
            if (TimeOnly.FromDateTime(local) < settings.ReminderTime) continue;
            var claimed = await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE checksheets.notification_settings SET last_reminder_date = {today} WHERE plant_id = {plantId} AND (last_reminder_date IS NULL OR last_reminder_date < {today})", ct);
            if (claimed == 0) continue;

            var cutoff = nowUtc.AddHours(-Math.Max(1, settings.ReminderAfterHours));
            var waiting = await db.Submissions.AsNoTracking()
                .Where(s => s.PlantId == plantId && s.Status == ApprovalStatuses.Pending && s.ApproverUserId != null && s.UpdatedUtc <= cutoff).ToListAsync(ct);
            foreach (var g in waiting.GroupBy(s => s.ApproverUserId!.Value))
                if (await notifier.ReminderAsync(g.Key, plantId, g.ToList(), nowUtc, ct)) sent++;
        }
        return sent;
    }
}

/// <summary>Runs <see cref="ReminderJob"/> every five minutes in the API host.</summary>
public sealed class ReminderService(IServiceScopeFactory scopes, IOptions<CheckSheetsOptions> options, TimeProvider clock, ILogger<ReminderService> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!options.Value.RunReminders) return;
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(5), clock, stop); }
            catch (OperationCanceledException) { break; }
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ReminderJob>().RunAsync(clock.GetUtcNow().UtcDateTime, stop);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Check Sheets reminder run failed"); }
        }
    }
}
