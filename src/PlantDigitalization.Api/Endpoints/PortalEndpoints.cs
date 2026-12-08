using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Portal;
using PlantDigitalization.Platform.Security;

namespace PlantDigitalization.Api.Endpoints;

/// <summary>What the shell needs: the user, their permissions, the launcher and where to land.</summary>
public static class PortalEndpoints
{
    public static void MapPortalEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/portal").RequireAuthorization().AddEndpointFilter<ValidationFilter>();

        // Allowed while a password change is pending, so the shell can show the change-password page.
        g.MapGet("/me", async (HttpContext http, PlatformDbContext db, AccessService access, PortalService portal) =>
        {
            if (http.User.GetUserId() is not { } id) return Results.Unauthorized();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.IsActive);
            if (user is null) return Results.Unauthorized();

            var profile = await access.GetAsync(id);
            var modules = user.MustChangePassword ? Array.Empty<LauncherModule>() : PortalService.ModulesFor(profile, await portal.ActiveModulesAsync());
            var plantIds = profile.Plants.Select(p => p.PlantId).ToList();
            var plants = await db.Plants.AsNoTracking().Where(p => plantIds.Contains(p.Id)).OrderBy(p => p.Name).ToListAsync();

            return Results.Ok(new
            {
                user.Id, user.UserName, user.Email, user.DisplayName, user.PreferredLanguage, user.MustChangePassword, user.LastSignInUtc,
                profile.IsSuperAdmin,
                CanAdminister = !user.MustChangePassword && PortalService.CanAdminister(profile),
                Permissions = user.MustChangePassword ? Array.Empty<string>() : profile.AllPermissions.OrderBy(p => p).ToArray(),
                Modules = modules,
                Landing = PortalService.LandingFor(modules),
                Plants = plants.Select(p =>
                {
                    var grant = profile.For(p.Id)!;
                    return new { p.Id, p.Code, p.Name, p.TimeZone, Roles = grant.RoleKeys, Permissions = grant.Permissions.OrderBy(x => x) };
                }),
            });
        });

        // The user's own sessions (devices), to end any they do not recognise.
        g.MapGet("/sessions", async (HttpContext http, PlatformDbContext db, TimeProvider clock) =>
        {
            var id = http.User.GetUserId()!.Value;
            var now = clock.GetUtcNow().UtcDateTime;
            var current = SessionService.CurrentSessionId(http);
            var rows = await db.Sessions.AsNoTracking()
                .Where(s => s.UserId == id && s.RevokedUtc == null && s.AbsoluteExpiresUtc > now && s.IdleExpiresUtc > now)
                .OrderByDescending(s => s.LastSeenUtc).ToListAsync();
            return Results.Ok(rows.Select(s => new { s.Id, s.CreatedUtc, s.LastSeenUtc, s.IpAddress, s.UserAgent, Current = s.Id == current }));
        });

        g.MapDelete("/sessions/{sessionId:guid}", async (Guid sessionId, HttpContext http, PlatformDbContext db, SessionService sessions) =>
        {
            var id = http.User.GetUserId()!.Value;
            if (!await db.Sessions.AnyAsync(s => s.Id == sessionId && s.UserId == id)) return ModuleResults.NotFound();
            await sessions.RevokeAsync(sessionId, SessionReasons.SignOut);
            return Results.NoContent();
        });
    }
}
