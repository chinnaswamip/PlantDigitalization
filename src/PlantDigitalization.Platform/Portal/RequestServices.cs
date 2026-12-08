using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Platform.Portal;

/// <summary>The signed-in user's access, for modules.</summary>
public sealed class CurrentAccess(IHttpContextAccessor http, AccessService access) : ICurrentAccess
{
    private AccessProfile? _profile;

    public async Task<AccessProfile> GetAsync(CancellationToken ct = default)
    {
        if (_profile is not null) return _profile;
        var user = http.HttpContext?.User;
        _profile = user?.GetUserId() is { } id ? await access.GetAsync(id, ct) : AccessProfile.Anonymous;
        return _profile;
    }
}

/// <summary>The audit writer modules use; who, where and which request come from the current request.</summary>
public sealed class RequestAuditWriter(IHttpContextAccessor http, AuditService audit) : IAuditWriter
{
    public Task WriteAsync(string? moduleKey, string action, string entityType, string entityId,
        Guid? plantId = null, object? details = null, CancellationToken ct = default) =>
        audit.WriteAsync(AuditContextOf(http.HttpContext), action, entityType, entityId, plantId, details, ct, moduleKey);

    public static AuditContext AuditContextOf(HttpContext? ctx) => ctx is null
        ? new AuditContext(null, "system", null)
        : new AuditContext(ctx.User.GetUserId(), ctx.User.GetUserName(), ctx.GetClientIp(),
            ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null, CorrelationId(ctx));

    public static string CorrelationId(HttpContext ctx) => Activity.Current?.TraceId.ToString() ?? ctx.TraceIdentifier;
}

/// <summary>
/// Hook for a second sign-in factor. The default asks for none. An implementation (TOTP, e-mail code, WebAuthn)
/// returns true for users who must complete it; sign-in then stops before a session is issued.
/// </summary>
public interface ISecondFactor
{
    Task<bool> IsRequiredAsync(Guid userId, CancellationToken ct = default);
}

public sealed class NoSecondFactor : ISecondFactor
{
    public Task<bool> IsRequiredAsync(Guid userId, CancellationToken ct = default) => Task.FromResult(false);
}
