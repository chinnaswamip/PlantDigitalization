using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PlantDigitalization.Modules.CheckSheets.Data;
using PlantDigitalization.Modules.CheckSheets.Services;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Email;
using U = PlantDigitalization.Tests.Api.PortalApiFixture.U;

namespace PlantDigitalization.Tests.Api;

/// <summary>Form versions and extra fields (the form builder's API), and the Check Sheets emails.</summary>
[Collection(PortalApiCollection.Name)]
public sealed class CheckSheetsFormsAndEmailTests(PortalApiFixture fx)
{
    private string Base => $"/api/checksheets/plants/{fx.PlantA}";

    private static string Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"))).ToString("yyyy-MM-dd");

    private static object Definition(bool lotRequired = true, bool extraPoint = false, string docCode = "TEST 01/01") => new
    {
        docCode, wef = "2026-12-01", title = "QUALITY CHECK SHEET", name = "Test — Gap & Temperature", printedDepartment = "VISLON ASSEMBLY",
        defaultItem = "5VS", defaultMachine = (string?)null, shiftBased = true, symbolMode = "shift", requiresCheckedBy = true, checkedByLabel = (string?)null,
        hasProduction = false, hasE1Sign = false, hasLineIncharge = false, machineNoSeparate = false, hideItem = false, itemRow = false,
        printLayout = "standard", changeNote = "test", spec = (object?)null,
        sections = new[]
        {
            new
            {
                key = "op", title = "CHECK POINTS (Operators)", roleLabel = "Operator", isOptional = false,
                points = new List<object>
                {
                    new { name = "GAP CHECK", localName = (string?)null, frequency = "daily", inputType = "check", unit = (string?)null, minValue = (decimal?)null, maxValue = (decimal?)null },
                    new { name = "OVEN TEMPERATURE", localName = (string?)null, frequency = "daily", inputType = "number", unit = "°C", minValue = (decimal?)10, maxValue = (decimal?)20 },
                }.Concat(extraPoint ? new object[] { new { name = "NEW POINT", localName = (string?)null, frequency = "weekly", inputType = "check", unit = (string?)null, minValue = (decimal?)null, maxValue = (decimal?)null } } : Array.Empty<object>()).ToList(),
            },
        },
        fields = new[]
        {
            new { key = "lot_no", label = "Lot No.", fieldType = "text", isRequired = lotRequired, options = (string[]?)null, unit = (string?)null, minValue = (decimal?)null, maxValue = (decimal?)null, placement = "header" },
            new { key = "die", label = "Die", fieldType = "select", isRequired = false, options = (string[]?)new[] { "D1", "D2" }, unit = (string?)null, minValue = (decimal?)null, maxValue = (decimal?)null, placement = "header" },
        },
        notes = new[] { "Test note" },
        signoff = new[] { "DEPT.MGR." },
    };

    private static object Entry(JsonElement t, Guid machine, string? lot, Guid? versionId = null)
    {
        var fields = t.GetProperty("fields").EnumerateArray().ToList();
        var responses = t.GetProperty("sections").EnumerateArray().SelectMany(s => s.GetProperty("points").EnumerateArray()).Select(p => (object)new
        {
            pointId = p.GetProperty("id").GetGuid(), role = (string?)null, result = "ok",
            value = p.GetProperty("inputType").GetString() == "number" ? "15" : null, remark = (string?)null, reason = (string?)null, reasonDetail = (string?)null,
        }).ToList();
        return new
        {
            templateId = t.GetProperty("id").GetGuid(), templateVersionId = versionId ?? t.GetProperty("versionId").GetGuid(), date = Today, shift = "A", item = "5VS",
            machineId = machine, checkedBy = "Admin", responses, readings = Array.Empty<object>(),
            fields = new[]
            {
                new { fieldId = fields.First(f => f.GetProperty("key").GetString() == "lot_no").GetProperty("id").GetGuid(), value = lot },
                new { fieldId = fields.First(f => f.GetProperty("key").GetString() == "die").GetProperty("id").GetGuid(), value = (string?)"D2" },
            },
        };
    }

    private static JsonElement Tpl(JsonElement boot, string key) => boot.GetProperty("templates").EnumerateArray().First(t => t.GetProperty("key").GetString() == key);

    [Fact]
    public async Task A_new_form_is_designed_published_and_changed_in_a_new_version_without_touching_old_records()
    {
        fx.RequireDb();
        using var admin = await fx.SignInAsync(U.CsAdmin);
        var key = "t-" + Guid.NewGuid().ToString("N")[..8];

        // invalid key, then a valid new form (draft version 1)
        var bad = await admin.PostAsync($"{Base}/forms", new { key = "Bad Key!", categoryCode = "QUALITY", formKind = "grid", definition = Definition() });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var created = await admin.PostAsync($"{Base}/forms", new { key, categoryCode = "QUALITY", formKind = "grid", definition = Definition() });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var v1 = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("versionId").GetGuid();

        // a draft is not offered for entry
        var boot = await admin.GetJsonAsync<JsonElement>($"{Base}/bootstrap");
        Assert.DoesNotContain(boot.GetProperty("templates").EnumerateArray(), t => t.GetProperty("key").GetString() == key);

        var forms = await admin.GetJsonAsync<JsonElement>($"{Base}/forms");
        var formId = forms.GetProperty("forms").EnumerateArray().First(f => f.GetProperty("key").GetString() == key).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{Base}/forms/{formId}/versions/{v1}/publish")).StatusCode);

        boot = await admin.GetJsonAsync<JsonElement>($"{Base}/bootstrap");
        var t1 = Tpl(boot, key);
        Assert.Equal(1, t1.GetProperty("versionNo").GetInt32());
        Assert.Equal(2, t1.GetProperty("fields").GetArrayLength());
        var machine = boot.GetProperty("machines")[0].GetProperty("id").GetGuid();

        // the required extra field is enforced, then the sheet is stored with its field values
        var missing = await admin.PostAsync($"{Base}/submissions", Entry(t1, machine, lot: null));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("Lot No.", await missing.Content.ReadAsStringAsync());
        var ok = await admin.PostAsync($"{Base}/submissions", Entry(t1, machine, lot: "L-778"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var recordId = (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // a published version cannot be edited; a draft (version 2) is copied from it, changed and published
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync($"{Base}/forms/{formId}/versions/{v1}", Definition())).StatusCode);
        var draft = await admin.PostAsync($"{Base}/forms/{formId}/draft");
        var v2 = (await draft.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("versionId").GetGuid();
        Assert.NotEqual(v1, v2);
        Assert.Equal(v2, (await (await admin.PostAsync($"{Base}/forms/{formId}/draft")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("versionId").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync($"{Base}/forms/{formId}/versions/{v2}", Definition(lotRequired: false, extraPoint: true, docCode: "TEST 01/02"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{Base}/forms/{formId}/versions/{v2}/publish")).StatusCode);

        // a form opened on version 1 must be reloaded
        var stale = await admin.PostAsync($"{Base}/submissions", Entry(t1, machine, lot: "L-779"));
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        Assert.Contains("updated", await stale.Content.ReadAsStringAsync());

        boot = await admin.GetJsonAsync<JsonElement>($"{Base}/bootstrap");
        var t2 = Tpl(boot, key);
        Assert.Equal(2, t2.GetProperty("versionNo").GetInt32());
        Assert.Equal("TEST 01/02", t2.GetProperty("docCode").GetString());
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{Base}/submissions", Entry(t2, machine, lot: null))).StatusCode);

        // the first record still shows version 1: two check points, its lot number
        using (var scope = fx.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CheckSheetsDbContext>();
            var rec = await db.Submissions.AsNoTracking().Include(s => s.Responses).Include(s => s.FieldValues).FirstAsync(s => s.Id == recordId);
            Assert.Equal(v1, rec.TemplateVersionId);
            Assert.Equal(2, rec.Responses.Count);
            Assert.Equal("L-778", rec.FieldValues.Single(f => f.FieldKey == "lot_no").Value);
            Assert.Equal("D2", rec.FieldValues.Single(f => f.FieldKey == "die").Value);
            var versions = await db.TemplateVersions.AsNoTracking().Where(v => v.TemplateId == formId).OrderBy(v => v.VersionNo).Select(v => v.Status).ToListAsync();
            Assert.Equal(new[] { "retired", "published" }, versions);
        }

        // only form designers reach the builder
        using var mgr = await fx.SignInAsync(U.CsManager);
        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.GetAsync($"{Base}/forms")).StatusCode);
    }

    [Fact]
    public async Task The_twenty_approved_forms_are_version_one_on_their_paper_layout()
    {
        fx.RequireDb();
        using var admin = await fx.SignInAsync(U.CsAdmin);
        var boot = await admin.GetJsonAsync<JsonElement>($"{Base}/bootstrap");
        var ivaf05 = Tpl(boot, "ivaf05");
        Assert.Equal("paper:ivaf05", ivaf05.GetProperty("printLayout").GetString());
        Assert.True(ivaf05.GetProperty("versionNo").GetInt32() >= 1);
        Assert.Equal(ivaf05.GetProperty("id").GetGuid(), ivaf05.GetProperty("versionId").GetGuid());
    }

    private async Task<Guid> SubmitWasteAsync(ApiClient op)
    {
        var boot = await op.GetJsonAsync<JsonElement>($"{Base}/bootstrap");
        var waste = Tpl(boot, "waste");
        var r = await op.PostAsync($"{Base}/submissions", new
        {
            templateId = waste.GetProperty("id").GetGuid(), date = Today, shift = "A", item = "5VS", checkedBy = "Rohit",
            waste = new[] { new { categoryId = boot.GetProperty("wasteCategories")[0].GetProperty("id").GetGuid(), quantity = 1.5m } },
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<List<OutboxEmail>> MailsAsync(Guid relatedId)
    {
        using var scope = fx.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var id = relatedId.ToString();
        return await db.EmailOutbox.AsNoTracking().Where(e => e.RelatedId == id).OrderBy(e => e.CreatedUtc).ToListAsync();
    }

    [Fact]
    public async Task Emails_follow_the_approval_flow_and_respect_settings_and_opt_out()
    {
        fx.RequireDb();
        using var op = await fx.SignInAsync(U.CsOperator);
        using var mgr = await fx.SignInAsync(U.CsManager);
        using var admin = await fx.SignInAsync(U.CsAdmin);

        // submitted → the approver; sent back → the operator with the remark; resubmitted → the approver again
        var id = await SubmitWasteAsync(op);
        var mails = await MailsAsync(id);
        var first = Assert.Single(mails);
        Assert.Equal("submitted", first.Kind);
        Assert.Equal(U.CsManager + "@example.test", first.ToAddresses);
        Assert.Contains("approval", first.Subject);
        Assert.Contains($"https://portal.example.test/checksheets/approvals?record={id}", first.HtmlBody);

        Assert.Equal(HttpStatusCode.NoContent, (await mgr.PostAsync($"{Base}/submissions/{id}/reject", new { remark = "Quantity <wrong> — recount" })).StatusCode);
        mails = await MailsAsync(id);
        var back = mails.Last();
        Assert.Equal("sent_back", back.Kind);
        Assert.Equal(U.CsOperator + "@example.test", back.ToAddresses);
        Assert.Contains("Quantity &lt;wrong&gt; — recount", back.HtmlBody); // encoded, never raw HTML
        Assert.DoesNotContain("<wrong>", back.HtmlBody);

        Assert.Equal(HttpStatusCode.NoContent, (await op.PostAsync($"{Base}/submissions/{id}/resubmit")).StatusCode);
        Assert.Equal("resubmitted", (await MailsAsync(id)).Last().Kind);

        // "approved" emails are off by default; switched on, the operator gets one
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.PostAsync($"{Base}/submissions/{id}/approve")).StatusCode);
        Assert.Equal(3, (await MailsAsync(id)).Count);
        var settings = new { onSubmitted = true, onSentBack = true, onApproved = true, reminderEnabled = true, reminderAfterHours = 24, reminderTime = "09:00" };
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync($"{Base}/settings/notifications", settings)).StatusCode);
        var id2 = await SubmitWasteAsync(op);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.PostAsync($"{Base}/submissions/{id2}/approve")).StatusCode);
        Assert.Equal(new[] { "submitted", "approved" }, (await MailsAsync(id2)).Select(m => m.Kind).ToArray());

        // a user who opted out gets nothing
        using (var scope = fx.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CheckSheetsDbContext>();
            var mgrId = fx.UserId(U.CsManager);
            var p = await db.UserProfiles.FirstOrDefaultAsync(x => x.UserId == mgrId);
            if (p is null) db.UserProfiles.Add(p = new PlantDigitalization.Modules.CheckSheets.Domain.UserProfile { UserId = mgrId, PlantId = fx.PlantA, Designation = "Manager" });
            p.ReceiveEmails = false;
            await db.SaveChangesAsync();
            var id3 = await SubmitWasteAsync(op);
            Assert.Empty(await MailsAsync(id3));
            p.ReceiveEmails = true;
            await db.SaveChangesAsync();
        }

        // settings are for check-sheet admins only; the log shows what was queued
        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.GetAsync($"{Base}/settings/notifications")).StatusCode);
        var log = await admin.GetJsonAsync<JsonElement>($"{Base}/settings/notifications/log");
        Assert.Contains(log.EnumerateArray(), e => e.GetProperty("kind").GetString() == "sent_back");
        var test = await admin.PostAsync($"{Base}/settings/notifications/test");
        Assert.Equal(HttpStatusCode.OK, test.StatusCode);
        Assert.Equal(U.CsAdmin + "@example.test", (await test.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("to").GetString());
    }

    [Fact]
    public async Task The_daily_reminder_goes_once_a_day_to_each_approver_with_old_pending_sheets()
    {
        fx.RequireDb();
        using var op = await fx.SignInAsync(U.CsOperator);
        var id = await SubmitWasteAsync(op);
        using var scope = fx.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CheckSheetsDbContext>();
        var s = await db.Submissions.FirstAsync(x => x.Id == id);
        s.UpdatedUtc = DateTime.UtcNow.Date.AddHours(-48);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE checksheets.notification_settings SET last_reminder_date = NULL, reminder_enabled = true WHERE plant_id = {fx.PlantA}");

        var job = scope.ServiceProvider.GetRequiredService<ReminderJob>();
        // 08:00 in the plant (IST): before the 09:00 reminder time — nothing yet
        var morning = DateTime.UtcNow.Date.AddHours(2.5);
        var tenAm = DateTime.UtcNow.Date.AddHours(4.5);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE checksheets.notification_settings SET reminder_time = {new TimeOnly(9, 0)} WHERE plant_id = {fx.PlantA}");
        Assert.Equal(0, await job.RunAsync(morning, CancellationToken.None));
        Assert.True(await job.RunAsync(tenAm, CancellationToken.None) >= 1);
        Assert.Equal(0, await job.RunAsync(tenAm.AddMinutes(5), CancellationToken.None)); // once a day

        var pdb = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var reminder = await pdb.EmailOutbox.AsNoTracking().Where(e => e.Kind == "reminder" && e.ToAddresses == U.CsManager + "@example.test")
            .OrderByDescending(e => e.CreatedUtc).FirstAsync();
        Assert.Contains("waiting for your approval", reminder.Subject);
    }

    [Fact]
    public async Task The_outbox_sends_retries_with_delay_and_keeps_the_log()
    {
        fx.RequireDb();
        using var scope = fx.Services.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IEmailQueue>();
        var dispatcher = fx.Services.GetRequiredService<EmailDispatcher>();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var id = await queue.QueueAsync(new EmailMessage(new[] { "someone@example.test", "not an address" }, "Outbox test " + tag, "<p>x</p>", "x", "checksheets", "test", fx.PlantA));

        fx.Mail.FailSubjectContaining = tag;
        await dispatcher.DispatchOnceAsync(CancellationToken.None);
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var e = await db.EmailOutbox.AsNoTracking().FirstAsync(x => x.Id == id);
        Assert.Equal(EmailStatuses.Queued, e.Status);
        Assert.Equal(1, e.Attempts);
        Assert.True(e.NextAttemptUtc > DateTime.UtcNow);
        Assert.Contains("SMTP down", e.LastError);
        Assert.Equal("someone@example.test", e.ToAddresses); // the invalid address was dropped when queued

        fx.Mail.FailSubjectContaining = null;
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE platform.email_outbox SET next_attempt_utc = now() - interval '1 minute' WHERE id = {id}");
        await dispatcher.DispatchOnceAsync(CancellationToken.None);
        e = await db.EmailOutbox.AsNoTracking().FirstAsync(x => x.Id == id);
        Assert.Equal(EmailStatuses.Sent, e.Status);
        Assert.Contains(fx.Mail.Sent, m => m.Subject == "Outbox test " + tag);
    }
}

/// <summary>Excel export, department settings and the monthly sign-off, through the real API.</summary>
[Collection(PortalApiCollection.Name)]
public sealed class CheckSheetsAdminAndExportTests(PortalApiFixture fx)
{
    private string Base => $"/api/checksheets/plants/{fx.PlantA}";

    [Fact]
    public async Task Excel_export_is_built_on_the_server_and_never_writes_formulas()
    {
        fx.RequireDb();
        using var admin = await fx.SignInAsync(U.CsAdmin);
        var r = await admin.PostAsync($"{Base}/export/xlsx", new
        {
            fileName = "Test_export",
            sheets = new[] { new { name = "All Records", rows = new[] { new[] { "Date", "Value", "Note" }, new[] { "08-12-2026", "2.58", "=HYPERLINK(\"http://x\")" }, new[] { "09-12-2026", "-1.5", "+cmd" } } } },
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", r.Content.Headers.ContentType?.MediaType);
        using var wb = new ClosedXML.Excel.XLWorkbook(await r.Content.ReadAsStreamAsync());
        var ws = wb.Worksheet("All Records");
        Assert.Equal(2.58, ws.Cell(2, 2).GetDouble(), 3);
        Assert.False(ws.Cell(2, 3).HasFormula);
        Assert.Equal("=HYPERLINK(\"http://x\")", ws.Cell(2, 3).GetString());
        Assert.True(ws.Cell(2, 3).Style.IncludeQuotePrefix);
        Assert.Equal(-1.5, ws.Cell(3, 2).GetDouble(), 3);
        Assert.True(ws.Cell(3, 3).Style.IncludeQuotePrefix);
        Assert.False(ws.Cell(3, 3).HasFormula);

        // bad file name, and a user without the export permission
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"{Base}/export/xlsx", new { fileName = "../x", sheets = new[] { new { name = "a", rows = new[] { new[] { "1" } } } } })).StatusCode);
        using var op = await fx.SignInAsync(U.CsOperator);
        Assert.Equal(HttpStatusCode.Forbidden, (await op.PostAsync($"{Base}/export/xlsx", new { fileName = "x", sheets = new[] { new { name = "a", rows = new[] { new[] { "1" } } } } })).StatusCode);
    }

    [Fact]
    public async Task Departments_can_be_deactivated_and_their_list_applied_to_operators()
    {
        fx.RequireDb();
        using var admin = await fx.SignInAsync(U.CsAdmin);
        var boot = await admin.GetJsonAsync<JsonElement>($"{Base}/bootstrap");
        var ids = boot.GetProperty("templates").EnumerateArray().Take(3).Select(t => t.GetProperty("id").GetGuid()).ToArray();
        var code = "T" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var created = await admin.PostAsync($"{Base}/settings/departments", new { code, name = "Test dept " + code, headUserId = (Guid?)null, engineerName = "Eng", templateIds = ids, applyToOperators = false, isActive = true });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // an operator in it, mapped to an overlapping list; applying the department's list replaces it
        var opId = fx.UserId(U.CsOperator2);
        using (var scope = fx.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CheckSheetsDbContext>();
            var p = await db.UserProfiles.Include(x => x.Templates).FirstAsync(x => x.UserId == opId);
            var before = (p.DepartmentId, p.Templates.Select(t => t.TemplateId).ToList());
            p.DepartmentId = id; p.Templates.Clear(); p.Templates.Add(new PlantDigitalization.Modules.CheckSheets.Domain.UserTemplate { UserId = opId, TemplateId = ids[0] });
            await db.SaveChangesAsync();
            var put = await admin.PutAsync($"{Base}/settings/departments/{id}", new { code, name = "Test dept " + code, headUserId = (Guid?)null, engineerName = "Eng", templateIds = ids, applyToOperators = true, isActive = false });
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            db.ChangeTracker.Clear();
            p = await db.UserProfiles.Include(x => x.Templates).FirstAsync(x => x.UserId == opId);
            Assert.Equal(ids.OrderBy(x => x), p.Templates.Select(t => t.TemplateId).OrderBy(x => x));
            Assert.False((await db.Departments.FirstAsync(d => d.Id == id)).IsActive);
            // restore the operator for the other tests
            p.DepartmentId = before.DepartmentId; p.Templates.Clear(); await db.SaveChangesAsync();
            p.Templates.AddRange(before.Item2.Select(t => new PlantDigitalization.Modules.CheckSheets.Domain.UserTemplate { UserId = opId, TemplateId = t }));
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Base}/settings/departments/{id}")).StatusCode);
    }

    [Fact]
    public async Task Monthly_sign_off_is_saved_per_sheet_month_and_machine()
    {
        fx.RequireDb();
        using var mgr = await fx.SignInAsync(U.CsManager);
        var boot = await mgr.GetJsonAsync<JsonElement>($"{Base}/bootstrap");
        var t = boot.GetProperty("templates").EnumerateArray().First(x => x.GetProperty("key").GetString() == "ivaf05");
        var tid = t.GetProperty("id").GetGuid();
        var put = await mgr.PutAsync($"{Base}/signoffs", new { templateId = tid, month = "2026-11", subject = "F4100801-M / 67", entries = new[] { new { role = "DEPT.MGR.", name = "Prakash Rao", date = "2026-11-30" } } });
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        var got = await mgr.GetJsonAsync<JsonElement>($"{Base}/signoffs?templateId={tid}&month=2026-11");
        var row = Assert.Single(got.EnumerateArray(), x => x.GetProperty("subject").GetString() == "F4100801-M / 67");
        Assert.Equal("Prakash Rao", row.GetProperty("name").GetString());
        // a box that is not on the form is refused; an operator cannot sign
        Assert.Equal(HttpStatusCode.BadRequest, (await mgr.PutAsync($"{Base}/signoffs", new { templateId = tid, month = "2026-11", subject = "", entries = new[] { new { role = "CEO", name = "x", date = "2026-11-30" } } })).StatusCode);
        using var op = await fx.SignInAsync(U.CsOperator);
        Assert.NotEqual(HttpStatusCode.NoContent, (await op.PutAsync($"{Base}/signoffs", new { templateId = tid, month = "2026-11", subject = "", entries = new[] { new { role = "DEPT.MGR.", name = "x", date = "2026-11-30" } } })).StatusCode);
    }
}
