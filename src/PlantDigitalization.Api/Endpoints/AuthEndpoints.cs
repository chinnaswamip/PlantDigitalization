using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Branding;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Portal;
using PlantDigitalization.Platform.Security;

namespace PlantDigitalization.Api.Endpoints;

public sealed record LoginRequest(
    [property: Required, StringLength(256)] string UserName,
    [property: Required, StringLength(PasswordPolicyValidator.MaxLength)] string Password,
    [property: StringLength(512)] string? ReturnUrl = null);

public sealed record ChangePasswordRequest(
    [property: Required, StringLength(PasswordPolicyValidator.MaxLength)] string CurrentPassword,
    [property: Required, StringLength(PasswordPolicyValidator.MaxLength)] string NewPassword);

public sealed record ForgotPasswordRequest([property: Required, StringLength(256)] string UserName);

public static class AuthEndpoints
{
    public const string LoginRateLimit = "login";
    public const string SensitiveRateLimit = "sensitive";

    /// <summary>One answer for every failed sign-in, so nobody can learn which user names exist or are locked.</summary>
    public const string SignInFailedMessage = "Incorrect user name or password, or the account is temporarily locked.";

    public static void MapAuthEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/auth").AddEndpointFilter<ValidationFilter>();

        // The SPA calls this on start and after sign-in/out to get a fresh anti-forgery token.
        g.MapGet("/antiforgery", (HttpContext http, IAntiforgery af) =>
        {
            var tokens = af.GetAndStoreTokens(http);
            http.Response.Cookies.Append("XSRF-TOKEN", tokens.RequestToken!, new CookieOptions
            {
                HttpOnly = false, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict,
                Path = http.Request.PathBase.HasValue ? http.Request.PathBase.Value : "/",
            });
            return Results.NoContent();
        }).AllowAnonymous();

        g.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(LoginRateLimit);

        g.MapPost("/logout", async (HttpContext http, SignInManager<AppUser> signIn, AuditService audit) =>
        {
            if (http.User.GetUserId() is { } id)
                await audit.WriteAsync(RequestAuditWriter.AuditContextOf(http), AuditActions.SignOut, "user", id.ToString());
            // Revokes the server-side session row; the cookie alone is worthless afterwards.
            await signIn.SignOutAsync();
            return Results.NoContent();
        }).AllowAnonymous();

        g.MapPost("/change-password", async (ChangePasswordRequest req, HttpContext http, UserManager<AppUser> users,
            SignInManager<AppUser> signIn, SessionService sessions, AuditService audit, TimeProvider clock) =>
        {
            if (http.User.GetUserId() is not { } id || await users.FindByIdAsync(id.ToString()) is not { IsActive: true } user) return Results.Unauthorized();
            var result = await users.ChangePasswordAsync(user, req.CurrentPassword, req.NewPassword);
            if (!result.Succeeded)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    [result.Errors.Any(e => e.Code == "PasswordMismatch") ? "currentPassword" : "newPassword"] = result.Errors.Select(e => e.Description).ToArray(),
                });
            user.MustChangePassword = false;
            user.PasswordChangedUtc = clock.GetUtcNow().UtcDateTime;
            await users.UpdateAsync(user);
            // Every other session of this user ends; this one continues with a refreshed ticket.
            await sessions.RevokeAllAsync(user.Id, SessionReasons.PasswordChanged, SessionService.CurrentSessionId(http));
            await signIn.RefreshSignInAsync(user);
            await audit.WriteAsync(RequestAuditWriter.AuditContextOf(http), AuditActions.PasswordChanged, "user", id.ToString());
            return Results.NoContent();
        }).RequireAuthorization().RequireRateLimiting(SensitiveRateLimit);

        // No e-mail is sent by this installation. The answer is the same whether or not the user exists;
        // an administrator resets the password, and the request is in the audit log for them.
        g.MapPost("/forgot-password", async (ForgotPasswordRequest req, HttpContext http, UserManager<AppUser> users, AuditService audit) =>
        {
            var user = await users.FindByNameAsync(req.UserName.Trim());
            if (user is { IsActive: true })
                await audit.WriteAsync(RequestAuditWriter.AuditContextOf(http) with { UserId = user.Id, UserName = user.UserName ?? "" },
                    AuditActions.PasswordResetRequested, "user", user.Id.ToString());
            return Results.Ok(new { message = "If the account exists, your administrator has been notified and will reset the password." });
        }).AllowAnonymous().RequireRateLimiting(SensitiveRateLimit);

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
            });
        }).AllowAnonymous();
    }

    private static async Task<IResult> LoginAsync(LoginRequest req, HttpContext http, SignInManager<AppUser> signIn, UserManager<AppUser> users,
        AuditService audit, AccessService access, PortalService portal, ISecondFactor secondFactor, IPasswordHasher<AppUser> hasher,
        TimeProvider clock)
    {
        var name = req.UserName.Trim();
        var user = await users.FindByNameAsync(name) ?? (name.Contains('@') ? await users.FindByEmailAsync(name) : null);
        var who = RequestAuditWriter.AuditContextOf(http) with { UserId = user?.Id, UserName = user?.UserName ?? name };

        if (user is null || !user.IsActive)
        {
            // Same work as a real check, so response time does not reveal whether the user exists.
            hasher.VerifyHashedPassword(new AppUser(), DummyHash.Value, req.Password);
            await audit.WriteAsync(who, AuditActions.SignInFailed, "user", user?.Id.ToString() ?? "unknown", details: new { reason = user is null ? "unknown-user" : "inactive" });
            return Failed();
        }

        var result = await signIn.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            await audit.WriteAsync(who, AuditActions.LockedOut, "user", user.Id.ToString());
            return Failed();
        }
        if (!result.Succeeded)
        {
            await audit.WriteAsync(who, AuditActions.SignInFailed, "user", user.Id.ToString(), details: new { reason = "password" });
            return Failed();
        }

        if (await secondFactor.IsRequiredAsync(user.Id))
            return Results.Ok(new { secondFactorRequired = true });

        // A fresh session row and key; whatever session this browser had before is revoked (no fixation).
        await signIn.SignInAsync(user, isPersistent: false);
        user.LastSignInUtc = clock.GetUtcNow().UtcDateTime;
        await users.UpdateAsync(user);
        await audit.WriteAsync(who, AuditActions.SignIn, "user", user.Id.ToString());

        access.Invalidate(user.Id);
        var profile = await access.GetAsync(user.Id);
        var modules = PortalService.ModulesFor(profile, await portal.ActiveModulesAsync());
        var landing = PortalService.LandingFor(modules);
        var redirect = PortalService.SafeReturnUrl(req.ReturnUrl, modules, PortalService.CanAdminister(profile)) ?? landing.Route;
        return Results.Ok(new { redirect, landing = landing.Kind, user.MustChangePassword });

        static IResult Failed() => Results.Problem(statusCode: 401, title: SignInFailedMessage);
    }

    private static readonly Lazy<string> DummyHash = new(() => new Argon2PasswordHasher().HashPassword(new AppUser(), Guid.NewGuid().ToString()));
}
