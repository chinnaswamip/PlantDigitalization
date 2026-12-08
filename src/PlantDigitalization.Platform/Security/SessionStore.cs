using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Portal;

namespace PlantDigitalization.Platform.Security;

public sealed class AuthSessionOptions
{
    public const string SectionName = "Auth";

    /// <summary>Default idle timeout; a role can set its own (the strictest of a user's roles applies).</summary>
    public int IdleMinutes { get; set; } = 30;

    /// <summary>Default absolute lifetime of a session, however active it is.</summary>
    public int AbsoluteHours { get; set; } = 12;

    /// <summary>
    /// Cookie name. "__Host-" makes browsers insist on Secure, Path=/ and no Domain. Use a plain name only when
    /// the app is mounted under a path next to other apps on the same host.
    /// </summary>
    public string CookieName { get; set; } = "__Host-pd.session";
}

public static class SessionReasons
{
    public const string SignOut = "sign-out";
    public const string IdleTimeout = "idle-timeout";
    public const string Expired = "expired";
    public const string UserInactive = "user-inactive";
    public const string PasswordChanged = "password-changed";
    public const string PasswordReset = "password-reset";
    public const string Deactivated = "deactivated";
    public const string RevokedByAdmin = "revoked-by-admin";
    public const string NewSignIn = "new-sign-in";
}

/// <summary>
/// Server-side sessions for the authentication cookie. The cookie carries only a random 256-bit key; the
/// database keeps its SHA-256 hash with the encrypted ticket, the idle and absolute expiry, and the device.
/// Every request is checked against the row, so logout, password change and deactivation end a session at once,
/// and any service that can read the table can validate a session without in-process state.
/// </summary>
public sealed class DbTicketStore(IServiceScopeFactory scopes, IDataProtectionProvider dp, IOptions<AuthSessionOptions> options, TimeProvider clock)
    : ITicketStore
{
    /// <summary>The current session's row id, put on the ticket when it is read back.</summary>
    public const string SessionIdItem = "pd.session";

    private static readonly TimeSpan TouchEvery = TimeSpan.FromSeconds(30);
    private readonly IDataProtector _protector = dp.CreateProtector("PlantDigitalization.Sessions.v1");

    public static byte[] Hash(string key) => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key));

    public Task<string> StoreAsync(AuthenticationTicket ticket) => StoreAsync(ticket, null!, CancellationToken.None);

    public async Task<string> StoreAsync(AuthenticationTicket ticket, HttpContext httpContext, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var access = scope.ServiceProvider.GetRequiredService<AccessService>();
        var userId = ticket.Principal.GetUserId() ?? throw new InvalidOperationException("A session needs a user.");

        var o = options.Value;
        var (idle, absolute) = await access.SessionLimitsAsync(userId, o.IdleMinutes, o.AbsoluteHours, cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        var key = Base64Url(RandomNumberGenerator.GetBytes(32));

        ticket.Properties.IssuedUtc = now;
        ticket.Properties.ExpiresUtc = now.AddHours(absolute);
        ticket.Properties.AllowRefresh = false;

        db.Sessions.Add(new UserSession
        {
            TokenHash = Hash(key),
            UserId = userId,
            CreatedUtc = now,
            LastSeenUtc = now,
            IdleMinutes = idle,
            IdleExpiresUtc = now.AddMinutes(idle),
            AbsoluteExpiresUtc = now.AddHours(absolute),
            IpAddress = httpContext?.GetClientIp(),
            UserAgent = Truncate(httpContext?.Request.Headers.UserAgent.ToString(), 512),
            Ticket = Protect(ticket),
        });
        await db.SaveChangesAsync(cancellationToken);
        return key;
    }

    public Task<AuthenticationTicket?> RetrieveAsync(string key) => RetrieveAsync(key, null!, CancellationToken.None);

    public async Task<AuthenticationTicket?> RetrieveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var hash = Hash(key);
        var session = await db.Sessions.FirstOrDefaultAsync(s => s.TokenHash == hash && s.RevokedUtc == null, cancellationToken);
        if (session is null) return null;

        var now = clock.GetUtcNow().UtcDateTime;
        var userActive = await db.Users.AnyAsync(u => u.Id == session.UserId && u.IsActive, cancellationToken);
        var reason = !userActive ? SessionReasons.UserInactive
            : now >= session.AbsoluteExpiresUtc ? SessionReasons.Expired
            : now >= session.IdleExpiresUtc ? SessionReasons.IdleTimeout
            : null;
        if (reason is not null)
        {
            session.RevokedUtc = now;
            session.RevokeReason = reason;
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }

        if (now - session.LastSeenUtc >= TouchEvery)
        {
            session.LastSeenUtc = now;
            session.IdleExpiresUtc = Min(now.AddMinutes(session.IdleMinutes), session.AbsoluteExpiresUtc);
            await db.SaveChangesAsync(cancellationToken);
        }

        var ticket = Unprotect(session.Ticket);
        if (ticket is null) return null;
        ticket.Properties.Items[SessionIdItem] = session.Id.ToString("N");
        return ticket;
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket) => RenewAsync(key, ticket, null!, CancellationToken.None);

    public async Task RenewAsync(string key, AuthenticationTicket ticket, HttpContext httpContext, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var hash = Hash(key);
        ticket.Properties.Items.Remove(SessionIdItem);
        var bytes = Protect(ticket);
        await db.Sessions.Where(s => s.TokenHash == hash && s.RevokedUtc == null)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Ticket, bytes), cancellationToken);
    }

    public Task RemoveAsync(string key) => RemoveAsync(key, null!, CancellationToken.None);

    public async Task RemoveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var hash = Hash(key);
        var now = clock.GetUtcNow().UtcDateTime;
        await db.Sessions.Where(s => s.TokenHash == hash && s.RevokedUtc == null)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RevokedUtc, now).SetProperty(s => s.RevokeReason, SessionReasons.SignOut), cancellationToken);
    }

    private byte[] Protect(AuthenticationTicket ticket) => _protector.Protect(TicketSerializer.Default.Serialize(ticket));

    private AuthenticationTicket? Unprotect(byte[] data)
    {
        try { return TicketSerializer.Default.Deserialize(_protector.Unprotect(data)); }
        catch (CryptographicException) { return null; }
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    private static string? Truncate(string? v, int max) => string.IsNullOrEmpty(v) ? null : v.Length <= max ? v : v[..max];
    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Ends sessions on the server: one, all of a user's, or all but the current one.</summary>
public sealed class SessionService(PlatformDbContext db, TimeProvider clock)
{
    public async Task<int> RevokeAllAsync(Guid userId, string reason, Guid? exceptSessionId = null, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.Sessions.Where(s => s.UserId == userId && s.RevokedUtc == null && (exceptSessionId == null || s.Id != exceptSessionId))
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RevokedUtc, now).SetProperty(s => s.RevokeReason, reason), ct);
    }

    public async Task<bool> RevokeAsync(Guid sessionId, string reason, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.Sessions.Where(s => s.Id == sessionId && s.RevokedUtc == null)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RevokedUtc, now).SetProperty(s => s.RevokeReason, reason), ct) > 0;
    }

    /// <summary>The session the current request runs under, from the ticket the store returned.</summary>
    public static Guid? CurrentSessionId(HttpContext http)
    {
        var props = http.Features.Get<Microsoft.AspNetCore.Authentication.IAuthenticateResultFeature>()?.AuthenticateResult?.Properties;
        return props is not null && props.Items.TryGetValue(DbTicketStore.SessionIdItem, out var v) && Guid.TryParseExact(v, "N", out var id) ? id : null;
    }

    /// <summary>Wires the store into the Identity application cookie.</summary>
    public static void Configure(CookieAuthenticationOptions o, AuthSessionOptions s, bool development)
    {
        o.Cookie.Name = s.CookieName;
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = development && !s.CookieName.StartsWith("__Host-", StringComparison.Ordinal)
            ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        if (s.CookieName.StartsWith("__Host-", StringComparison.Ordinal)) o.Cookie.Path = "/";
        o.ExpireTimeSpan = TimeSpan.FromHours(s.AbsoluteHours);
        // Expiry is enforced on the server row (idle and absolute); the cookie itself is never re-issued.
        o.SlidingExpiration = false;
    }

    /// <summary>The claim the cookie handler stores the session key in.</summary>
    private const string SessionKeyClaim = "Microsoft.AspNetCore.Authentication.Cookies-SessionId";

    /// <summary>
    /// No session fixation: ASP.NET's cookie handler would re-use the session key of a cookie the browser already
    /// sends when it signs a user in. On the sign-in request this revokes that session and hides the cookie from the
    /// handler, so every sign-in gets a brand-new key. Must run before authentication.
    /// </summary>
    /// <remarks>
    /// The login page fetches its anti-forgery token with <paramref name="tokenPath"/>?purpose=sign-in; that request is
    /// treated as anonymous too (the session is hidden, not revoked), so the token matches the anonymous sign-in request.
    /// </remarks>
    public static IApplicationBuilder UseFreshSessionOnSignIn(IApplicationBuilder app, PathString signInPath, PathString tokenPath) => app.Use(async (ctx, next) =>
    {
        var signIn = HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Path.Equals(signInPath, StringComparison.OrdinalIgnoreCase);
        var token = HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path.Equals(tokenPath, StringComparison.OrdinalIgnoreCase) &&
                    ctx.Request.Query["purpose"] == "sign-in";
        if (signIn || token)
        {
            var options = ctx.RequestServices.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(Microsoft.AspNetCore.Identity.IdentityConstants.ApplicationScheme);
            var name = options.Cookie.Name!;
            var value = options.CookieManager.GetRequestCookie(ctx, name);
            if (!string.IsNullOrEmpty(value))
            {
                var key = options.TicketDataFormat.Unprotect(value)?.Principal.FindFirst(SessionKeyClaim)?.Value;
                if (signIn && key is not null && options.SessionStore is not null)
                    await options.SessionStore.RemoveAsync(key, ctx, ctx.RequestAborted);

                // Drop the cookie (and any chunks: nameC1, nameC2…) from the request, keeping the others byte for byte.
                var kept = ctx.Request.Headers.Cookie.ToString().Split(';')
                    .Select(c => c.Trim())
                    .Where(c => c.Length > 0 && !(c.StartsWith(name + "=", StringComparison.Ordinal) ||
                                                  (c.StartsWith(name + "C", StringComparison.Ordinal) && c.IndexOf('=') > name.Length + 1 &&
                                                   c[(name.Length + 1)..c.IndexOf('=')].All(char.IsDigit))));
                ctx.Request.Headers.Cookie = string.Join("; ", kept);
            }
        }
        await next();
    });
}
