using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Tests.Api;

/// <summary>
/// Deny by default, proved over every API endpoint the app maps (core and modules): each must declare a permission
/// or be on a short reviewed list; anonymous calls get 401; a signed-in user without the permission gets 403;
/// a permitted user never gets 401/403 or a server error.
/// </summary>
[Collection(PortalApiCollection.Name)]
public sealed partial class EndpointCoverageTests(PortalApiFixture fx)
{
    /// <summary>Endpoints anyone may call, by design.</summary>
    private static readonly HashSet<string> Anonymous = new()
    {
        "GET /api/auth/antiforgery", "POST /api/auth/login", "POST /api/auth/logout", "POST /api/auth/forgot-password",
        "GET /api/branding", "* /api/{**rest}",
    };

    /// <summary>Endpoints any signed-in user may call (their own profile, sessions, password; their plants for pickers).</summary>
    private static readonly HashSet<string> SignedInOnly = new()
    {
        "GET /api/portal/me", "GET /api/portal/sessions", "DELETE /api/portal/sessions/{sessionId:guid}",
        "POST /api/auth/change-password", "GET /api/admin/plants",
    };

    public sealed record Ep(string Method, string Pattern, bool AllowAnonymous, bool HasPermission, bool Form = false)
    {
        public string Key => $"{Method} {Pattern}";
        public override string ToString() => Key;
    }

    private List<Ep> Endpoints()
    {
        var source = fx.Services.GetRequiredService<EndpointDataSource>();
        var list = new List<Ep>();
        foreach (var e in source.Endpoints.OfType<RouteEndpoint>())
        {
            var pattern = "/" + e.RoutePattern.RawText!.TrimStart('/');
            if (!pattern.StartsWith("/api/", StringComparison.Ordinal)) continue;
            var methods = e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? new[] { "*" };
            var anonymous = e.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var permission = e.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(a => a.Policy?.StartsWith(PermissionEndpointExtensions.PolicyPrefix, StringComparison.Ordinal) == true);
            var form = e.Metadata.GetMetadata<IAcceptsMetadata>()?.ContentTypes.Any(t => t.StartsWith("multipart/", StringComparison.Ordinal)) == true;
            list.AddRange(methods.Select(m => new Ep(m, pattern, anonymous, permission, form)));
        }
        return list;
    }

    [Fact]
    public void Every_api_endpoint_declares_a_permission_or_is_on_the_reviewed_list()
    {
        fx.RequireDb();
        var endpoints = Endpoints();
        Assert.True(endpoints.Count > 40, $"Only {endpoints.Count} endpoints found");

        var undeclared = endpoints.Where(e => !e.HasPermission && !Anonymous.Contains(e.Key) && !SignedInOnly.Contains(e.Key)).Select(e => e.Key).ToList();
        Assert.True(undeclared.Count == 0, "Endpoints without a permission check: " + string.Join(", ", undeclared));

        var unexpectedAnonymous = endpoints.Where(e => e.AllowAnonymous && !Anonymous.Contains(e.Key)).Select(e => e.Key).ToList();
        Assert.True(unexpectedAnonymous.Count == 0, "Unexpected anonymous endpoints: " + string.Join(", ", unexpectedAnonymous));
    }

    [Fact]
    public async Task Every_protected_endpoint_answers_401_without_a_session()
    {
        fx.RequireDb();
        using var c = fx.Anonymous();
        var failures = new List<string>();
        foreach (var e in Endpoints().Where(e => !e.AllowAnonymous))
        {
            var res = await SendAsync(c, e, Fill(e.Pattern));
            if (res.StatusCode != HttpStatusCode.Unauthorized) failures.Add($"{e.Key} → {(int)res.StatusCode}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public async Task Every_permission_endpoint_answers_403_to_a_user_without_the_permission()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(PortalApiFixture.U.NoModule);
        var failures = new List<string>();
        foreach (var e in Endpoints().Where(e => e.HasPermission))
        {
            var res = await SendAsync(c, e, Fill(e.Pattern));
            if (res.StatusCode != HttpStatusCode.Forbidden) failures.Add($"{e.Key} → {(int)res.StatusCode}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public async Task Module_endpoints_answer_403_to_a_user_of_another_module()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(PortalApiFixture.U.MonitorOnly);
        var failures = new List<string>();
        foreach (var e in Endpoints().Where(e => e.HasPermission && e.Pattern.StartsWith("/api/sample/", StringComparison.Ordinal)))
        {
            var res = await SendAsync(c, e, Fill(e.Pattern));
            if (res.StatusCode != HttpStatusCode.Forbidden) failures.Add($"{e.Key} → {(int)res.StatusCode}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public async Task A_permitted_user_is_let_through_every_read_endpoint_without_server_errors()
    {
        fx.RequireDb();
        using var c = await fx.SignInAsync(PortalApiFixture.U.Admin);
        var failures = new List<string>();
        foreach (var e in Endpoints().Where(e => e.Method == "GET" && (e.HasPermission || SignedInOnly.Contains(e.Key))))
        {
            var url = Fill(e.Pattern, fx.PlantA, fx.MachineA1);
            if (url.Contains("/scopes/values", StringComparison.Ordinal)) url += "?moduleKey=monitoring&type=machine";
            var res = await c.GetAsync(url);
            var code = (int)res.StatusCode;
            // 404 is the right answer for an id that does not exist; anything 401/403/5xx is a failure.
            if (code is 401 or 403 or >= 500) failures.Add($"{e.Key} → {code}: {await res.Content.ReadAsStringAsync()}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static Task<HttpResponseMessage> SendAsync(ApiClient c, Ep e, string url)
    {
        var method = e.Method == "*" ? "GET" : e.Method;
        var req = new HttpRequestMessage(new HttpMethod(method), url);
        if (e.Form)
        {
            var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent("%PDF-1.7"u8.ToArray()), "file", "probe.pdf");
            req.Content = form;
        }
        else if (method is "POST" or "PUT" or "PATCH") req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        return c.Http.SendAsync(req);
    }

    /// <summary>Turns a route pattern into a URL: guids for ids (the given plant / machine where named), "monitoring" for keys.</summary>
    private static string Fill(string pattern, Guid? plant = null, Guid? machine = null) =>
        Param().Replace(pattern, m =>
        {
            var name = m.Groups["name"].Value;
            var constraint = m.Groups["c"].Value;
            if (name == "plantId" && plant is { } p) return p.ToString();
            if (name == "machineId" && machine is { } mm) return mm.ToString();
            return constraint == "guid" ? Guid.NewGuid().ToString() : "monitoring";
        });

    [GeneratedRegex(@"\{(?<name>[a-zA-Z]+)(:(?<c>[a-z]+))?\}")]
    private static partial Regex Param();
}
