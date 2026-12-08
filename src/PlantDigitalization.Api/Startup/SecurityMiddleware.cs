using Microsoft.AspNetCore.Antiforgery;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Portal;

namespace PlantDigitalization.Api.Startup;

public static class SecurityMiddleware
{
    /// <summary>Response headers that close common browser attack paths. The SPA needs nothing inline.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        ctx.Response.OnStarting(() =>
        {
            var h = ctx.Response.Headers;
            h["X-Content-Type-Options"] = "nosniff";
            h["X-Frame-Options"] = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Cross-Origin-Opener-Policy"] = "same-origin";
            h["Cross-Origin-Resource-Policy"] = "same-origin";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=(), interest-cohort=()";
            if (!h.ContainsKey("Content-Security-Policy"))
                h["Content-Security-Policy"] =
                    "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; " +
                    "connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'";
            h.Remove("X-Powered-By");
            h.Remove("Server");
            // Authenticated data must not sit in browser or proxy caches.
            if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/hubs"))
            {
                h.CacheControl = "no-store";
                h.Pragma = "no-cache";
            }
            return Task.CompletedTask;
        });
        await next();
    });

    /// <summary>Returns the request's correlation id to the client, and adds it to every log line of the request.</summary>
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var id = RequestAuditWriter.CorrelationId(ctx);
        ctx.Response.Headers["X-Correlation-Id"] = id;
        using (Serilog.Context.LogContext.PushProperty("CorrelationId", id))
            await next();
    });

    /// <summary>
    /// Every state-changing API call must carry the anti-forgery header the SPA reads
    /// from the XSRF-TOKEN cookie. The SignalR hub is exempt: its cookie is SameSite=Strict.
    /// </summary>
    public static IApplicationBuilder UseApiAntiforgery(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var method = ctx.Request.Method;
        var unsafeMethod = !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));
        if (unsafeMethod && ctx.Request.Path.StartsWithSegments("/api"))
        {
            var af = ctx.RequestServices.GetRequiredService<IAntiforgery>();
            if (!await af.IsRequestValidAsync(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { title = "The page has expired. Reload and try again.", status = 400 });
                return;
            }
        }
        await next();
    });

    /// <summary>Records refused API calls (403) by signed-in users as security events.</summary>
    public static IApplicationBuilder UseAccessDeniedAudit(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        await next();
        if (ctx.Response.StatusCode == StatusCodes.Status403Forbidden && ctx.Request.Path.StartsWithSegments("/api") && ctx.User.GetUserId() is not null)
        {
            var audit = ctx.RequestServices.GetRequiredService<AuditService>();
            await audit.WriteAsync(RequestAuditWriter.AuditContextOf(ctx), AuditActions.AccessDenied, "endpoint",
                $"{ctx.Request.Method} {ctx.Request.Path}", details: null, ct: CancellationToken.None);
        }
    });
}
