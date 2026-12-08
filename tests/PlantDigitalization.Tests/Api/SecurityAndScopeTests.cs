using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Data;
using U = PlantDigitalization.Tests.Api.PortalApiFixture.U;

namespace PlantDigitalization.Tests.Api;

[Collection(PortalApiCollection.Name)]
public sealed class LauncherTests(PortalApiFixture fx)
{
    private static async Task<JsonElement> MeAsync(ApiClient c) => await c.GetJsonAsync<JsonElement>("/api/portal/me");

    private static string[] ModuleKeys(JsonElement me) => me.GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("key").GetString()!).ToArray();

    [Fact]
    public async Task Single_module_user_lands_in_the_module()
    {
        fx.RequireDb();
        using var c = fx.Anonymous();
        var res = await c.LoginAsync(U.MonitorOnly, PortalApiFixture.Password);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("/monitoring", body.GetProperty("redirect").GetString());
        var me = await MeAsync(c);
        Assert.Equal(new[] { "monitoring" }, ModuleKeys(me));
        Assert.Equal("module", me.GetProperty("landing").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Multi_module_user_lands_on_home_and_sees_both_modules()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.Multi);
        var me = await MeAsync(c);
        Assert.Equal(new[] { "monitoring", "sample" }, ModuleKeys(me).Order().ToArray());
        Assert.Equal("home", me.GetProperty("landing").GetProperty("kind").GetString());
        Assert.False(me.GetProperty("canAdminister").GetBoolean());
    }

    [Fact]
    public async Task No_module_user_gets_the_no_modules_page()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.NoModule);
        var me = await MeAsync(c);
        Assert.Empty(ModuleKeys(me));
        Assert.Equal("no-modules", me.GetProperty("landing").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Check_sheets_is_a_module_of_its_own()
    {
        fx.RequireDb();
        using var c = fx.Anonymous();
        var login = await (await c.LoginAsync(U.Checks, PortalApiFixture.Password)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("/checksheets", login.GetProperty("redirect").GetString());
        Assert.Equal(new[] { "checksheets" }, ModuleKeys(await MeAsync(c)));

        var boot = await c.GetJsonAsync<JsonElement>($"/api/checksheets/plants/{fx.PlantA}/bootstrap");
        Assert.Equal(new[] { "checksheets.entries.create", "checksheets.sheets.view" },
            boot.GetProperty("me").GetProperty("can").EnumerateArray().Select(x => x.GetString()!).Order().ToArray());
        Assert.True(boot.GetProperty("templates").GetArrayLength() >= 20); // the 20 approved forms (other tests may add designed ones)

        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync($"/api/monitoring/plants/{fx.PlantA}/floor")).StatusCode);
        using var monitor = await fx.SignInAsync(U.MonitorOnly);
        Assert.Equal(HttpStatusCode.Forbidden, (await monitor.GetAsync($"/api/checksheets/plants/{fx.PlantA}/bootstrap")).StatusCode);
    }

    [Fact]
    public async Task Open_redirect_is_refused_and_a_permitted_return_url_is_kept()
    {
        fx.RequireDb();
        using var c = fx.Anonymous();
        var evil = await (await c.LoginAsync(U.MonitorOnly, PortalApiFixture.Password, "//evil.example/monitoring")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("/monitoring", evil.GetProperty("redirect").GetString());

        using var c2 = fx.Anonymous();
        var ok = await (await c2.LoginAsync(U.MonitorOnly, PortalApiFixture.Password, "/monitoring/reports")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("/monitoring/reports", ok.GetProperty("redirect").GetString());

        using var c3 = fx.Anonymous();
        var other = await (await c3.LoginAsync(U.MonitorOnly, PortalApiFixture.Password, "/sample/requests")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("/monitoring", other.GetProperty("redirect").GetString());
    }

    [Fact]
    public async Task Deactivating_a_module_closes_its_api_and_removes_it_from_the_launcher()
    {
        fx.RequireDb();
        using var admin = await fx.SignInAsync(U.Admin);
        using var user = await fx.SignInAsync(U.Multi);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/sample/requests")).StatusCode);
        try
        {
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync("/api/admin/modules/sample",
                new { displayName = "Sample Requests", description = "", icon = "clipboard", sortOrder = 90, isActive = false })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/sample/requests")).StatusCode);
            Assert.Equal(new[] { "monitoring" }, ModuleKeys(await MeAsync(user)));
        }
        finally
        {
            await admin.PutAsync("/api/admin/modules/sample", new { displayName = "Sample Requests", description = "", icon = "clipboard", sortOrder = 90, isActive = true });
        }
    }
}

[Collection(PortalApiCollection.Name)]
public sealed class AuthenticationSecurityTests(PortalApiFixture fx)
{
    private static string? SessionCookie(HttpResponseMessage res) =>
        res.Headers.TryGetValues("Set-Cookie", out var v) ? v.FirstOrDefault(x => x.StartsWith("__Host-pd.session=", StringComparison.Ordinal))?.Split(';')[0] : null;

    private HttpClient RawClient(string cookie)
    {
        var http = fx.Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false, AllowAutoRedirect = false });
        http.DefaultRequestHeaders.Add("Cookie", cookie);
        return http;
    }

    [Fact]
    public async Task Failed_sign_ins_look_the_same_and_lead_to_lockout()
    {
        fx.RequireDb();
        using var c = fx.Anonymous();
        var unknown = await c.LoginAsync("nobody.here", "whatever password 1");
        var wrong = await c.LoginAsync(U.Lockout, "wrong password 12345");
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        var a = await unknown.Content.ReadFromJsonAsync<JsonElement>();
        var b = await wrong.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(a.GetProperty("title").GetString(), b.GetProperty("title").GetString());

        for (var i = 0; i < 5; i++) await c.LoginAsync(U.Lockout, "wrong password 12345");
        var locked = await c.LoginAsync(U.Lockout, PortalApiFixture.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal(a.GetProperty("title").GetString(), (await locked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());

        using var scope = fx.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        Assert.True(await db.AuditEntries.AnyAsync(x => x.Action == "auth.locked-out" && x.UserName == U.Lockout));
        var details = await db.AuditEntries.Where(x => x.Details != null).Select(x => x.Details!).ToListAsync();
        Assert.DoesNotContain(details, d => d.Contains("wrong password", StringComparison.Ordinal) || d.Contains(PortalApiFixture.Password, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Logout_invalidates_the_session_on_the_server()
    {
        fx.RequireDb();
        using var c = fx.Anonymous();
        var login = await c.LoginAsync(U.MonitorOnly, PortalApiFixture.Password);
        var cookie = SessionCookie(login);
        Assert.NotNull(cookie);

        using (var replay = RawClient(cookie!)) Assert.Equal(HttpStatusCode.OK, (await replay.GetAsync("/api/portal/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync("/api/auth/logout")).StatusCode);
        using (var replay = RawClient(cookie!)) Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/portal/me")).StatusCode);
    }

    [Fact]
    public async Task Sign_in_issues_a_new_session_id()
    {
        fx.RequireDb();
        using var c = fx.Anonymous();
        var first = SessionCookie(await c.LoginAsync(U.MonitorOnly, PortalApiFixture.Password));
        var second = SessionCookie(await c.LoginAsync(U.MonitorOnly, PortalApiFixture.Password));
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first, second);
        using var replay = RawClient(first!);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/portal/me")).StatusCode);
    }

    [Fact]
    public async Task Idle_session_expires_on_the_server()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.Multi);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/portal/me")).StatusCode);
        using (var scope = fx.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var id = fx.UserId(U.Multi);
            await db.Sessions.Where(s => s.UserId == id && s.RevokedUtc == null)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.IdleExpiresUtc, DateTime.UtcNow.AddMinutes(-1)));
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/portal/me")).StatusCode);
    }

    [Fact]
    public async Task Role_timeouts_apply_the_strictest_value()
    {
        fx.RequireDb();
        using (var scope = fx.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            await db.PortalRoles.Where(r => r.Id == Roles.SupervisorId).ExecuteUpdateAsync(u => u.SetProperty(r => r.IdleTimeoutMinutes, 7));
        }
        try
        {
            using var c = await fx.SignInAsync(U.MonitorOnly);
            using var scope = fx.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var id = fx.UserId(U.MonitorOnly);
            var newest = await db.Sessions.Where(s => s.UserId == id).OrderByDescending(s => s.CreatedUtc).FirstAsync();
            Assert.Equal(7, newest.IdleMinutes);
        }
        finally
        {
            using var scope = fx.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().PortalRoles.Where(r => r.Id == Roles.SupervisorId)
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.IdleTimeoutMinutes, (int?)null));
        }
    }

    [Fact]
    public async Task Deactivating_a_user_ends_their_sessions()
    {
        fx.RequireDb();
        using var victim = await fx.SignInAsync(U.Victim);
        using var admin = await fx.SignInAsync(U.Admin);
        var id = fx.UserId(U.Victim);
        var res = await admin.PutAsync($"/api/admin/users/{id}", new
        {
            userName = U.Victim, email = (string?)null, displayName = U.Victim, isActive = false, password = (string?)null, preferredLanguage = "en",
            roles = new[] { new { roleId = Roles.SupervisorId, plantId = fx.PlantA } },
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await victim.GetAsync("/api/portal/me")).StatusCode);

        await admin.PutAsync($"/api/admin/users/{id}", new
        {
            userName = U.Victim, email = (string?)null, displayName = U.Victim, isActive = true, password = (string?)null, preferredLanguage = "en",
            roles = new[] { new { roleId = Roles.SupervisorId, plantId = fx.PlantA } },
        });
    }

    [Fact]
    public async Task Changing_the_password_ends_other_sessions()
    {
        fx.RequireDb();
        using var other = await fx.SignInAsync(U.ApproverA);
        using var c = await fx.SignInAsync(U.ApproverA);
        const string next = "A brand new passphrase 2";
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync("/api/auth/change-password", new { currentPassword = PortalApiFixture.Password, newPassword = next })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync("/api/portal/me")).StatusCode);
        await c.RefreshAntiforgeryAsync();
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/portal/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync("/api/auth/change-password", new { currentPassword = next, newPassword = PortalApiFixture.Password })).StatusCode);
    }

    [Fact]
    public async Task Weak_passwords_are_refused()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.RequesterA2);
        var res = await c.PostAsync("/api/auth/change-password", new { currentPassword = PortalApiFixture.Password, newPassword = "password1234" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var shortOne = await c.PostAsync("/api/auth/change-password", new { currentPassword = PortalApiFixture.Password, newPassword = "short pw" });
        Assert.Equal(HttpStatusCode.BadRequest, shortOne.StatusCode);
    }

    [Fact]
    public async Task State_changes_without_the_anti_forgery_token_are_rejected()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.RequesterA);
        c.Http.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        var res = await c.PostAsync("/api/sample/requests", new { plantId = fx.PlantA, lineId = (Guid?)null, title = "No token", details = "" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("expired", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unexpected_json_fields_are_rejected()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.RequesterA);
        var res = await c.PostAsync("/api/sample/requests", new { plantId = fx.PlantA, title = "Extra field", details = "", createdBy = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Invalid_input_is_rejected_by_the_server()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.RequesterA);
        var tooShort = await c.PostAsync("/api/sample/requests", new { plantId = fx.PlantA, title = "ab", details = "" });
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);
        var tooLong = await c.PostAsync("/api/sample/requests", new { plantId = fx.PlantA, title = new string('x', 201), details = "" });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        var notJson = await c.Http.PostAsync("/api/sample/requests", new StringContent("title=x", Encoding.UTF8, "application/x-www-form-urlencoded"));
        // No handler accepts that content type, so the request never reaches one.
        Assert.True((int)notJson.StatusCode is 400 or 404 or 415, $"got {(int)notJson.StatusCode}");
    }

    [Fact]
    public async Task Errors_carry_a_correlation_id_and_no_internal_details()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.RequesterA);
        var res = await c.Http.PostAsync("/api/sample/requests", new StringContent("{ not json", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("   at ", body);
        Assert.DoesNotContain("Exception", body);
        Assert.True(res.Headers.Contains("X-Correlation-Id"));
    }

    [Fact]
    public async Task Responses_carry_security_headers_and_no_banners()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.MonitorOnly);
        var res = await c.GetAsync("/api/portal/me");
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", res.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("frame-ancestors 'none'", res.Headers.GetValues("Content-Security-Policy").Single());
        Assert.DoesNotContain("unsafe-inline", res.Headers.GetValues("Content-Security-Policy").Single());
        Assert.True(res.Headers.CacheControl?.NoStore);
        Assert.False(res.Headers.Contains("Server"));
        Assert.False(res.Headers.Contains("X-Powered-By"));
        Assert.True(res.Headers.Contains("X-Correlation-Id"));
    }

    [Fact]
    public async Task Session_cookie_is_host_only_httponly_secure_and_strict()
    {
        fx.RequireDb();
        using var c = fx.Anonymous();
        var res = await c.LoginAsync(U.MonitorOnly, PortalApiFixture.Password);
        var header = res.Headers.GetValues("Set-Cookie").First(v => v.StartsWith("__Host-pd.session=", StringComparison.Ordinal)).ToLowerInvariant();
        Assert.Contains("httponly", header);
        Assert.Contains("secure", header);
        Assert.Contains("samesite=strict", header);
        Assert.Contains("path=/", header);
        Assert.DoesNotContain("domain=", header);
    }
}

[Collection(PortalApiCollection.Name)]
public sealed class ScopeAndApprovalTests(PortalApiFixture fx)
{
    private async Task<Guid> CreateAsync(ApiClient c, string title, Guid? plant = null, Guid? line = null)
    {
        var res = await c.PostAsync("/api/sample/requests", new { plantId = plant ?? fx.PlantA, lineId = line, title, details = "test" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Records_outside_the_users_plant_are_not_found()
    {
        fx.RequireDb();
        using var a = await fx.SignInAsync(U.RequesterA);
        using var b = await fx.SignInAsync(U.RequesterB);
        var id = await CreateAsync(a, "Plant A request");

        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/sample/requests/{id}")).StatusCode);
        var list = await b.GetJsonAsync<JsonElement[]>("/api/sample/requests");
        Assert.DoesNotContain(list, r => r.GetProperty("id").GetGuid() == id);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.PostAsync("/api/sample/requests", new { plantId = fx.PlantB, title = "Wrong plant", details = "" })).StatusCode);
    }

    [Fact]
    public async Task Changing_the_id_does_not_reach_someone_elses_record()
    {
        fx.RequireDb();
        using var owner = await fx.SignInAsync(U.RequesterA);
        using var other = await fx.SignInAsync(U.RequesterA2);
        var id = await CreateAsync(owner, "Owner's draft");

        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsync($"/api/sample/requests/{id}", new { plantId = fx.PlantA, title = "Hijacked", details = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/sample/requests/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/sample/requests/{id}/submit")).StatusCode);
        var after = await owner.GetJsonAsync<JsonElement>($"/api/sample/requests/{id}");
        Assert.Equal("Owner's draft", after.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Own_scope_shows_only_the_users_records()
    {
        fx.RequireDb();
        using var someone = await fx.SignInAsync(U.RequesterA);
        using var own = await fx.SignInAsync(U.OwnOnly);
        var theirs = await CreateAsync(someone, "Someone else's");
        var mine = await CreateAsync(own, "Mine");

        var list = await own.GetJsonAsync<JsonElement[]>("/api/sample/requests");
        Assert.Contains(list, r => r.GetProperty("id").GetGuid() == mine);
        Assert.DoesNotContain(list, r => r.GetProperty("id").GetGuid() == theirs);
        Assert.Equal(HttpStatusCode.NotFound, (await own.GetAsync($"/api/sample/requests/{theirs}")).StatusCode);
    }

    [Fact]
    public async Task Nobody_approves_their_own_submission_and_decisions_are_audited()
    {
        fx.RequireDb();
        using var self = await fx.SignInAsync(U.ApproverSelf);
        using var approver = await fx.SignInAsync(U.ApproverA);
        var id = await CreateAsync(self, "Needs approval");
        Assert.Equal(HttpStatusCode.OK, (await self.PostAsync($"/api/sample/requests/{id}/submit")).StatusCode);

        var own = await self.PostAsync($"/api/sample/requests/{id}/decision", new { approve = true, note = "mine" });
        Assert.Equal(HttpStatusCode.Forbidden, own.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await approver.PostAsync($"/api/sample/requests/{id}/decision", new { approve = true, note = "ok" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await approver.PostAsync($"/api/sample/requests/{id}/decision", new { approve = false, note = "again" })).StatusCode);

        using var scope = fx.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var changes = await db.AuditEntries.Where(a => a.Action == "sample.request.status-changed" && a.EntityId == id.ToString()).ToListAsync();
        Assert.Equal(2, changes.Count);
        Assert.All(changes, c => Assert.Equal("sample", c.ModuleKey));
        Assert.Contains(changes, c => c.Details!.Contains("\"to\":\"approved\""));
    }

    [Fact]
    public async Task Requester_without_approve_permission_gets_403()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.RequesterA);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync($"/api/sample/requests/{Guid.NewGuid()}/decision", new { approve = true, note = "" })).StatusCode);
    }

    [Fact]
    public async Task Operator_sees_only_the_machines_in_their_scope()
    {
        fx.RequireDb();
        using var op = await fx.SignInAsync(U.Operator);
        var floor = await op.GetJsonAsync<JsonElement>($"/api/monitoring/plants/{fx.PlantA}/floor");
        var machines = floor.GetProperty("machines").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(new[] { fx.MachineA2 }, machines);
        Assert.Equal(HttpStatusCode.Forbidden, (await op.GetAsync($"/api/monitoring/plants/{fx.PlantA}/reports/period")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await op.GetAsync($"/api/monitoring/machines/{fx.MachineA1}/heartbeats")).StatusCode);

        using var sup = await fx.SignInAsync(U.MonitorOnly);
        var all = await sup.GetJsonAsync<JsonElement>($"/api/monitoring/plants/{fx.PlantA}/floor");
        Assert.Equal(HttpStatusCode.OK, (await sup.GetAsync($"/api/monitoring/machines/{fx.MachineA1}/heartbeats")).StatusCode);
        Assert.Equal(2, all.GetProperty("machines").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await sup.GetAsync($"/api/monitoring/plants/{fx.PlantB}/floor")).StatusCode);
    }

    [Fact]
    public async Task Plant_admin_cannot_escalate()
    {
        fx.RequireDb();
        using var pa = await fx.SignInAsync(U.PlantAdminA);
        object NewUser(Guid role, Guid? plant) => new
        {
            userName = "t.esc." + Guid.NewGuid().ToString("N")[..6], email = (string?)null, displayName = "Escalation", isActive = true,
            password = "Escalation test passphrase", preferredLanguage = "en", roles = new[] { new { roleId = role, plantId = plant } },
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await pa.PostAsync("/api/admin/users", NewUser(Roles.SuperAdminId, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await pa.PostAsync("/api/admin/users", NewUser(Roles.SupervisorId, fx.PlantB))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pa.PostAsync("/api/admin/users", NewUser(Roles.SupervisorId, fx.PlantA))).StatusCode);

        var users = await pa.GetJsonAsync<JsonElement[]>("/api/admin/users");
        Assert.DoesNotContain(users, u => u.GetProperty("userName").GetString() == U.Admin);
        Assert.Equal(HttpStatusCode.NotFound, (await pa.PostAsync($"/api/admin/users/{fx.UserId(U.Admin)}/reset-password", new { newPassword = "Taking over the admin 1" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await pa.PostAsync("/api/admin/roles", new
        {
            key = "sneaky", name = "Sneaky", description = "", isActive = true, requiresDataScope = false,
            idleTimeoutMinutes = (int?)null, absoluteTimeoutHours = (int?)null, permissions = new[] { "platform.modules.manage" },
        })).StatusCode);
    }

    [Fact]
    public async Task Admin_changes_to_roles_and_scopes_are_audited()
    {
        fx.RequireDb();
        using var admin = await fx.SignInAsync(U.Admin);
        var key = "auditor-" + Guid.NewGuid().ToString("N")[..6];
        var res = await admin.PostAsync("/api/admin/roles", new
        {
            key, name = "Auditor", description = "", isActive = true, requiresDataScope = false,
            idleTimeoutMinutes = 60, absoluteTimeoutHours = (int?)null, permissions = new[] { "platform.audit.view" },
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var scopes = await admin.PutAsync($"/api/admin/users/{fx.UserId(U.RequesterA2)}/scopes", new
        {
            moduleKey = "sample", rules = new[] { new { type = "line", value = fx.LineA1.ToString() } },
        });
        Assert.Equal(HttpStatusCode.NoContent, scopes.StatusCode);
        var invalid = await admin.PutAsync($"/api/admin/users/{fx.UserId(U.RequesterA2)}/scopes", new
        {
            moduleKey = "sample", rules = new[] { new { type = "machine", value = fx.MachineA1.ToString() } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        await admin.PutAsync($"/api/admin/users/{fx.UserId(U.RequesterA2)}/scopes", new { moduleKey = "sample", rules = Array.Empty<object>() });

        using var scope = fx.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        Assert.True(await db.AuditEntries.AnyAsync(a => a.Action == "access.role-saved"));
        Assert.True(await db.AuditEntries.AnyAsync(a => a.Action == "access.scopes-saved"));
    }
}

[Collection(PortalApiCollection.Name)]
public sealed class UploadTests(PortalApiFixture fx)
{
    private async Task<Guid> DraftAsync(ApiClient c)
    {
        var res = await c.PostAsync("/api/sample/requests", new { plantId = fx.PlantA, title = "With attachment", details = "" });
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> UploadAsync(ApiClient c, Guid id, string name, byte[] bytes, string contentType = "application/octet-stream")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", name);
        return c.Http.PostAsync($"/api/sample/requests/{id}/attachment", form);
    }

    private static byte[] Xlsx(bool withMacro)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var w = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
                w.Write("<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/></Types>");
            if (withMacro) using (var w = new StreamWriter(zip.CreateEntry("xl/vbaProject.bin").Open())) w.Write("Attribute VB_Name");
        }
        return ms.ToArray();
    }

    [Fact]
    public async Task A_valid_file_is_stored_and_served_only_as_an_attachment_to_permitted_users()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.RequesterA);
        var id = await DraftAsync(c);
        var res = await UploadAsync(c, id, "../../report.pdf", "%PDF-1.7\n%test\n"u8.ToArray(), "application/pdf");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("report.pdf", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("attachmentName").GetString());

        var download = await c.GetAsync($"/api/sample/requests/{id}/attachment");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("application/pdf", download.Content.Headers.ContentType!.MediaType);
        Assert.Contains("sandbox", download.Headers.GetValues("Content-Security-Policy").Single());

        using var b = await fx.SignInAsync(U.RequesterB);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/sample/requests/{id}/attachment")).StatusCode);
    }

    [Fact]
    public async Task Wrong_type_spoofed_extension_macro_and_oversize_files_are_rejected()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(U.RequesterA);
        var id = await DraftAsync(c);

        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(c, id, "drawing.svg", "<svg onload=alert(1)/>"u8.ToArray(), "image/svg+xml")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(c, id, "page.html", "<html></html>"u8.ToArray(), "text/html")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(c, id, "invoice.pdf", new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(c, id, "photo.png", "%PDF-1.4"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(c, id, "book.xlsm", Xlsx(withMacro: true))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(c, id, "book.xlsx", Xlsx(withMacro: true))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UploadAsync(c, id, "book.xlsx", Xlsx(withMacro: false))).StatusCode);

        var big = new byte[6 * 1024 * 1024];
        "%PDF-1.7"u8.CopyTo(big);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(c, id, "big.pdf", big, "application/pdf")).StatusCode);

        using var scope = fx.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        Assert.True(await db.AuditEntries.CountAsync(a => a.Action == "files.rejected") >= 6);
    }
}
