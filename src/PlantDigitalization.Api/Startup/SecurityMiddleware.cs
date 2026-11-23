using Microsoft.AspNetCore.Antiforgery;

namespace PlantDigitalization.Api.Startup;

public static class SecurityMiddleware
{
    /// <summary>Response headers that close common browser attack paths. The SPA needs nothing inline.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        h["Content-Security-Policy"] =
            "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; " +
            "connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
        await next();
    });

    /// <summary>
    /// Every state-changing API call must carry the anti-forgery header the SPA reads
    /// from the XSRF-TOKEN cookie. The SignalR hub is exempt: its cookie is SameSite=Strict.
    /// </summary>
    public static IApplicationBuilder UseApiAntiforgery(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var method = ctx.Request.Method;
        var unsafeMethod = HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsDelete(method) || HttpMethods.IsPatch(method);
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
}
