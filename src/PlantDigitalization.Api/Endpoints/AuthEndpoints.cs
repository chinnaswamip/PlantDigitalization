using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Branding;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Security;

namespace PlantDigitalization.Api.Endpoints;

public sealed record LoginRequest(string UserName, string Password, bool RememberMe);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public static class AuthEndpoints
{
    public const string LoginRateLimit = "login";

    public static void MapAuthEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/auth");

        // The SPA calls this on start and after sign-in/out to get a fresh anti-forgery token.
        g.MapGet("/antiforgery", (HttpContext http, IAntiforgery af) =>
        {
            var tokens = af.GetAndStoreTokens(http);
            http.Response.Cookies.Append("XSRF-TOKEN", tokens.RequestToken!, new CookieOptions
            {
                // Scoped to this application's path, so two installations on one domain (/gna-gears, /gna-gears-v2) keep their own token.
                HttpOnly = false, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict,
                Path = http.Request.PathBase.HasValue ? http.Request.PathBase.Value : "/",
            });
            return Results.NoContent();
        }).AllowAnonymous();

        g.MapPost("/login", async (LoginRequest req, HttpContext http, SignInManager<AppUser> signIn,
            UserManager<AppUser> users, AuditService audit, TimeProvider clock) =>
        {
            var name = req.UserName?.Trim() ?? "";
            var user = await users.FindByNameAsync(name) ?? await users.FindByEmailAsync(name);
            var who = new AuditContext(user?.Id, name, http.GetClientIp());

            if (user is null || !user.IsActive)
            {
                await audit.WriteAsync(who, AuditActions.SignInFailed, "user", user?.Id.ToString() ?? name);
                return Results.Problem(statusCode: 401, title: "Incorrect user name or password.");
            }

            var result = await signIn.PasswordSignInAsync(user, req.Password ?? "", req.RememberMe, lockoutOnFailure: true);
            if (result.IsLockedOut)
            {
                await audit.WriteAsync(who, AuditActions.LockedOut, "user", user.Id.ToString());
                return Results.Problem(statusCode: 423, title: "Too many failed attempts. The account is locked for 15 minutes.");
            }
            if (!result.Succeeded)
            {
                await audit.WriteAsync(who, AuditActions.SignInFailed, "user", user.Id.ToString());
                return Results.Problem(statusCode: 401, title: "Incorrect user name or password.");
            }

            user.LastSignInUtc = clock.GetUtcNow().UtcDateTime;
            await users.UpdateAsync(user);
            await audit.WriteAsync(who with { UserName = user.UserName ?? name }, AuditActions.SignIn, "user", user.Id.ToString());
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting(LoginRateLimit);

        g.MapPost("/logout", async (HttpContext http, SignInManager<AppUser> signIn, AuditService audit) =>
        {
            if (http.User.GetUserId() is { } id) await audit.WriteAsync(http.Audit(), AuditActions.SignOut, "user", id.ToString());
            await signIn.SignOutAsync();
            return Results.NoContent();
        }).AllowAnonymous();

        g.MapGet("/me", async (HttpContext http, PlatformDbContext db, AccessService access) =>
        {
            if (http.User.GetUserId() is not { } id) return Results.Unauthorized();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.IsActive);
            if (user is null) return Results.Unauthorized();

            var profile = await access.GetAsync(id);
            var plantIds = profile.Plants.Select(p => p.PlantId).ToList();
            var plants = await db.Plants.AsNoTracking().Where(p => plantIds.Contains(p.Id)).OrderBy(p => p.Name).ToListAsync();

            return Results.Ok(new
            {
                user.Id, user.UserName, user.Email, user.DisplayName, user.PreferredLanguage, user.MustChangePassword,
                profile.IsSuperAdmin,
                Permissions = profile.AllPermissions.OrderBy(p => p),
                Plants = plants.Select(p =>
                {
                    var grant = profile.For(p.Id)!;
                    return new { p.Id, p.Code, p.Name, p.TimeZone, Roles = grant.RoleKeys, Permissions = grant.Permissions.OrderBy(x => x), grant.SeesAllMachines };
                }),
            });
        }).AllowAnonymous();

        g.MapPost("/change-password", async (ChangePasswordRequest req, HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn, AuditService audit) =>
        {
            if (http.User.GetUserId() is not { } id || await users.FindByIdAsync(id.ToString()) is not { } user) return Results.Unauthorized();
            var result = await users.ChangePasswordAsync(user, req.CurrentPassword ?? "", req.NewPassword ?? "");
            if (!result.Succeeded) return Results.ValidationProblem(new Dictionary<string, string[]> { ["newPassword"] = result.Errors.Select(e => e.Description).ToArray() });
            user.MustChangePassword = false;
            await users.UpdateAsync(user);
            await signIn.RefreshSignInAsync(user);
            await audit.WriteAsync(http.Audit(), AuditActions.UserPasswordReset, "user", id.ToString(), details: new { self = true });
            return Results.NoContent();
        }).RequireAuthorization();

        // Public: the login page needs the customer name and logo before anyone signs in.
        app.MapGet("/api/branding", (IOptions<BrandingOptions> options) =>
        {
            var b = options.Value;
            return Results.Ok(new
            {
                b.ProductName,
                Customer = new { b.Customer.Name, b.Customer.ShortName, b.Customer.Site, b.Customer.Department, b.Customer.PrimaryColor,
                    LogoUrl = string.IsNullOrWhiteSpace(b.Customer.LogoFile) ? null : $"branding/{b.Customer.LogoFile}" },
                Vendor = new { b.Vendor.Name, b.Vendor.LegalSuffix, b.Vendor.FullName, b.Vendor.Website, b.Vendor.SupportEmail,
                    LogoUrl = string.IsNullOrWhiteSpace(b.Vendor.LogoFile) ? null : $"branding/{b.Vendor.LogoFile}" },
                Version = typeof(AuthEndpoints).Assembly.GetName().Version?.ToString(3),
                b.HiddenPages,
            });
        }).AllowAnonymous();
    }
}
