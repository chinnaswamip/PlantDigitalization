using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PlantDigitalization.Modules.CheckSheets.Data;
using U = PlantDigitalization.Tests.Api.PortalApiFixture.U;

namespace PlantDigitalization.Tests.Api;

/// <summary>The Check Sheets rules of the approved portal, through the real API.</summary>
[Collection(PortalApiCollection.Name)]
public sealed class CheckSheetsApiTests(PortalApiFixture fx)
{
    private string Base => $"/api/checksheets/plants/{fx.PlantA}";

    private static string Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"))).ToString("yyyy-MM-dd");

    private async Task<JsonElement> BootAsync(ApiClient c) => await c.GetJsonAsync<JsonElement>($"{Base}/bootstrap");

    private static JsonElement Template(JsonElement boot, string key) => boot.GetProperty("templates").EnumerateArray().First(t => t.GetProperty("key").GetString() == key);

    /// <summary>A complete, valid quality sheet (IVAF 05/04): two readings in standard, every point ✓ except one ✗ with a reason.</summary>
    private static object GridEntry(JsonElement boot, string key = "ivaf05", string? nokReason = "Damage / defect observed", bool oosWithoutRemark = false)
    {
        var t = Template(boot, key);
        var machine = boot.GetProperty("machines")[0].GetProperty("id").GetGuid();
        var responses = new List<object>();
        var first = true;
        foreach (var sec in t.GetProperty("sections").EnumerateArray())
            foreach (var p in sec.GetProperty("points").EnumerateArray())
            {
                var nok = first && sec.GetProperty("key").GetString() == "op";
                responses.Add(new { pointId = p.GetProperty("id").GetGuid(), role = (string?)null, result = nok ? "nok" : "ok", value = (string?)null, remark = (string?)null,
                    reason = nok ? nokReason : null, reasonDetail = (string?)null });
                if (nok) first = false;
            }
        var spec = t.GetProperty("spec");
        var readings = new List<object>
        {
            new { status = "ok", value = spec.GetProperty("nominal").GetDecimal(), reason = (string?)null, remark = (string?)null },
            oosWithoutRemark
                ? new { status = "above", value = spec.GetProperty("max").GetDecimal() + 0.05m, reason = (string?)"Die / tool wear", remark = (string?)null }
                : new { status = "ok", value = spec.GetProperty("min").GetDecimal(), reason = (string?)null, remark = (string?)null },
        };
        return new
        {
            templateId = t.GetProperty("id").GetGuid(), date = Today, shift = "A", item = "5VS", machineId = machine, machineNo = (string?)null,
            checkedBy = "Rohit Sharma", engineer = "Naveen Kumar", e1Sign = "Naveen Kumar", lineIncharge = (string?)null, production = 12.5m, remarks = "test",
            responses, readings, slider = (object?)null, breakdown = (object?)null, waste = (object?)null,
        };
    }

    [Fact]
    public async Task Bootstrap_brings_the_twenty_approved_sheets_and_the_plant_masters()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.CsOperator);
        var boot = await BootAsync(c);
        var keys = boot.GetProperty("templates").EnumerateArray().Select(t => t.GetProperty("key").GetString()).ToList();
        Assert.True(keys.Count >= 20); // the 20 approved forms (other tests may add designed ones)
        Assert.Contains("ivaf05", keys);
        Assert.Contains("slider", keys);
        Assert.Contains("waste", keys);
        Assert.Equal(new[] { "QUALITY", "ATTRIBUTE", "INSPECTION", "BREAKDOWN", "WASTE" }, boot.GetProperty("categories").EnumerateArray().Select(x => x.GetProperty("code").GetString()).ToArray());
        Assert.Equal(33, boot.GetProperty("machines").GetArrayLength());
        Assert.Equal(new[] { "A", "B", "C" }, boot.GetProperty("shifts").EnumerateArray().Select(x => x.GetProperty("code").GetString()).ToArray());
        var me = boot.GetProperty("me");
        Assert.Equal("A", me.GetProperty("shiftCode").GetString());
        Assert.Equal("Naveen Kumar", me.GetProperty("engineerName").GetString());
        Assert.Equal(U.CsManager, me.GetProperty("approverName").GetString());

        var ivaf05 = Template(boot, "ivaf05");
        Assert.Equal("IVAF 05/04", ivaf05.GetProperty("docCode").GetString());
        Assert.Equal(2.50m, ivaf05.GetProperty("spec").GetProperty("min").GetDecimal());
        Assert.Equal(2.66m, ivaf05.GetProperty("spec").GetProperty("max").GetDecimal());
    }

    [Fact]
    public async Task A_complete_sheet_goes_to_the_operators_manager_who_approves_it()
    {
        fx.RequireDb();
        using var op = await fx.SignInAsync(U.CsOperator);
        var boot = await BootAsync(op);
        var res = await op.PostAsync($"{Base}/submissions", GridEntry(boot));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var created = await res.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("pending", created.GetProperty("status").GetString());
        Assert.Equal(U.CsManager, created.GetProperty("approverName").GetString());

        // the operator cannot decide; another manager does not even see it; the assigned manager approves
        Assert.Equal(HttpStatusCode.Forbidden, (await op.PostAsync($"{Base}/submissions/{id}/approve")).StatusCode);
        using var other = await fx.SignInAsync(U.CsManager2);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"{Base}/submissions/{id}/approve")).StatusCode);
        using var mgr = await fx.SignInAsync(U.CsManager);
        var inbox = await mgr.GetJsonAsync<JsonElement>($"{Base}/approvals?status=pending");
        Assert.Contains(inbox.GetProperty("rows").EnumerateArray(), r => r.GetProperty("id").GetGuid() == id);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.PostAsync($"{Base}/submissions/{id}/approve")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.PostAsync($"{Base}/submissions/{id}/approve")).StatusCode);

        var detail = await op.GetJsonAsync<JsonElement>($"{Base}/submissions/{id}");
        Assert.Equal("approved", detail.GetProperty("record").GetProperty("status").GetString());
        Assert.Equal(new[] { "submitted", "approved" }, detail.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("action").GetString()).ToArray());
        var nok = detail.GetProperty("record").GetProperty("responses").EnumerateArray().Single(r => r.GetProperty("result").GetString() == "nok");
        Assert.Equal("Damage / defect observed", nok.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Sent_back_with_a_remark_then_resubmitted()
    {
        fx.RequireDb();
        using var op = await fx.SignInAsync(U.CsOperator);
        var id = (await (await op.PostAsync($"{Base}/submissions", GridEntry(await BootAsync(op)))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var mgr = await fx.SignInAsync(U.CsManager);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.PostAsync($"{Base}/submissions/{id}/reject", new { remark = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.PostAsync($"{Base}/submissions/{id}/reject", new { remark = "Reading not clear — please re-check." })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await op.PostAsync($"{Base}/submissions/{id}/resubmit")).StatusCode);
        var detail = await op.GetJsonAsync<JsonElement>($"{Base}/submissions/{id}");
        Assert.Equal("pending", detail.GetProperty("record").GetProperty("status").GetString());
        Assert.Equal(new[] { "submitted", "rejected", "resubmitted" }, detail.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("action").GetString()).ToArray());
    }

    [Fact]
    public async Task Every_cross_needs_a_reason_and_out_of_standard_values_need_reason_and_remarks()
    {
        fx.RequireDb();
        using var op = await fx.SignInAsync(U.CsOperator);
        var boot = await BootAsync(op);
        var noReason = await op.PostAsync($"{Base}/submissions", GridEntry(boot, nokReason: null));
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Contains("reason for ✗", await noReason.Content.ReadAsStringAsync());
        var oos = await op.PostAsync($"{Base}/submissions", GridEntry(boot, oosWithoutRemark: true));
        Assert.Equal(HttpStatusCode.BadRequest, oos.StatusCode);
        Assert.Contains("remarks", await oos.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Operators_only_fill_their_mapped_sheets_on_their_own_shift_for_today()
    {
        fx.RequireDb();
        using var op2 = await fx.SignInAsync(U.CsOperator2);
        var boot = await BootAsync(op2);
        Assert.Single(boot.GetProperty("me").GetProperty("templateIds").EnumerateArray());
        var refused = await op2.PostAsync($"{Base}/submissions", GridEntry(boot));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("not mapped", await refused.Content.ReadAsStringAsync());

        using var op = await fx.SignInAsync(U.CsOperator);
        var b = await BootAsync(op);
        var entry = JsonSerializer.SerializeToElement(GridEntry(b));
        var wrongShift = JsonSerializer.Deserialize<Dictionary<string, object?>>(entry.GetRawText())!;
        wrongShift["shift"] = "B";
        Assert.Contains("assigned", await (await op.PostAsync($"{Base}/submissions", wrongShift)).Content.ReadAsStringAsync());
        var yesterday = JsonSerializer.Deserialize<Dictionary<string, object?>>(entry.GetRawText())!;
        yesterday["date"] = DateOnly.Parse(Today).AddDays(-1).ToString("yyyy-MM-dd");
        Assert.Contains("today", await (await op.PostAsync($"{Base}/submissions", yesterday)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Admin_sees_all_teams_and_bulk_approves()
    {
        fx.RequireDb();
        using var op = await fx.SignInAsync(U.CsOperator);
        var boot = await BootAsync(op);
        var ids = new List<Guid>();
        for (var i = 0; i < 2; i++)
            ids.Add((await (await op.PostAsync($"{Base}/submissions", GridEntry(boot))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        using var admin = await fx.SignInAsync(U.CsAdmin);
        var inbox = await admin.GetJsonAsync<JsonElement>($"{Base}/approvals?status=pending");
        Assert.True(inbox.GetProperty("allTeams").GetBoolean());
        var r = await (await admin.PostAsync($"{Base}/approvals/approve-bulk", new { ids })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, r.GetProperty("approved").GetInt32());

        using var scope = fx.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CheckSheetsDbContext>();
        Assert.All(await db.Submissions.Where(s => ids.Contains(s.Id)).ToListAsync(), s => Assert.Equal("approved", s.Status));
    }

    [Fact]
    public async Task Waste_breakdown_and_slider_records_are_validated_and_stored()
    {
        fx.RequireDb();
        using var op = await fx.SignInAsync(U.CsOperator);
        var boot = await BootAsync(op);
        var machine = boot.GetProperty("machines")[0].GetProperty("id").GetGuid();
        var cats = boot.GetProperty("wasteCategories").EnumerateArray().ToList();
        var waste = await op.PostAsync($"{Base}/submissions", new
        {
            templateId = Template(boot, "waste").GetProperty("id").GetGuid(), date = Today, shift = "A", item = "5VS", checkedBy = "Rohit Sharma",
            waste = new[] { new { categoryId = cats[0].GetProperty("id").GetGuid(), quantity = 2.5m }, new { categoryId = cats[5].GetProperty("id").GetGuid(), quantity = 1m } },
        });
        Assert.Equal(HttpStatusCode.OK, waste.StatusCode);

        var noCategory = await op.PostAsync($"{Base}/submissions", new
        {
            templateId = Template(boot, "breakdown").GetProperty("id").GetGuid(), date = Today, machineId = machine,
            breakdown = new { description = "Sensor fault", minutes = 50, categories = Array.Empty<string>() },
        });
        Assert.Equal(HttpStatusCode.BadRequest, noCategory.StatusCode);
        var bd = await op.PostAsync($"{Base}/submissions", new
        {
            templateId = Template(boot, "breakdown").GetProperty("id").GetGuid(), date = Today, machineId = machine,
            breakdown = new { description = "Sensor fault", minutes = 50, doneBy = "Rohit Sharma", categories = new[] { "S", "E" } },
        });
        Assert.Equal(HttpStatusCode.OK, bd.StatusCode);
        var bdId = (await bd.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var bdRec = (await op.GetJsonAsync<JsonElement>($"{Base}/submissions/{bdId}")).GetProperty("record").GetProperty("breakdown");
        Assert.Equal("Major", bdRec.GetProperty("type").GetString());

        var slider = Template(boot, "slider");
        var responses = slider.GetProperty("sections")[0].GetProperty("points").EnumerateArray()
            .SelectMany(p => new[] { "op", "li" }.Select(role => (object)new { pointId = p.GetProperty("id").GetGuid(), role, result = "ok" })).ToList();
        var sl = await op.PostAsync($"{Base}/submissions", new
        {
            templateId = slider.GetProperty("id").GetGuid(), date = Today, machineId = machine, responses,
            slider = new { time = "10:30", from = "Logo A", to = "Logo B", @operator = "Rohit Sharma", lineIncharge = "Prakash Rao" },
        });
        Assert.Equal(HttpStatusCode.OK, sl.StatusCode);
    }

    [Fact]
    public async Task Admin_settings_link_an_operator_to_a_manager_and_map_sheets()
    {
        fx.RequireDb();
        using var admin = await fx.SignInAsync(U.CsAdmin);
        var settings = await admin.GetJsonAsync<JsonElement>($"{Base}/settings");
        var op2 = settings.GetProperty("users").EnumerateArray().First(u => u.GetProperty("userName").GetString() == U.CsOperator2);
        Assert.Equal("operator", op2.GetProperty("role").GetString());
        var dept = settings.GetProperty("departments")[0];
        var boot = await BootAsync(admin);
        var mgr2 = boot.GetProperty("approvers").EnumerateArray().First(a => a.GetProperty("displayName").GetString() == U.CsManager2).GetProperty("id").GetGuid();
        var sheets = new[] { Template(boot, "ivaf36").GetProperty("id").GetGuid(), Template(boot, "ivsf84").GetProperty("id").GetGuid() };
        var res = await admin.PutAsync($"{Base}/settings/users/{op2.GetProperty("id").GetGuid()}", new
        {
            employeeId = "24195", designation = "Permanent Operator", departmentId = dept.GetProperty("id").GetGuid(), shiftCode = "B",
            engineerName = "Parveen Yadav", approverUserId = mgr2, allSheets = false, templateIds = sheets,
        });
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        var dup = await admin.PutAsync($"{Base}/settings/users/{op2.GetProperty("id").GetGuid()}", new
        {
            employeeId = "24194", designation = "Permanent Operator", departmentId = (Guid?)null, shiftCode = "B", engineerName = (string?)null,
            approverUserId = (Guid?)null, allSheets = false, templateIds = sheets,
        });
        Assert.Equal(HttpStatusCode.BadRequest, dup.StatusCode);

        using var op = await fx.SignInAsync(U.CsOperator2);
        var me = (await BootAsync(op)).GetProperty("me");
        Assert.Equal("B", me.GetProperty("shiftCode").GetString());
        Assert.Equal(U.CsManager2, me.GetProperty("approverName").GetString());
        Assert.Equal(2, me.GetProperty("templateIds").GetArrayLength());

        // restore for the other tests
        await admin.PutAsync($"{Base}/settings/users/{op2.GetProperty("id").GetGuid()}", new
        {
            employeeId = "24195", designation = "Permanent Operator", departmentId = dept.GetProperty("id").GetGuid(), shiftCode = "A",
            engineerName = (string?)null, approverUserId = (Guid?)null, allSheets = false, templateIds = new[] { sheets[0] },
        });
    }
}
