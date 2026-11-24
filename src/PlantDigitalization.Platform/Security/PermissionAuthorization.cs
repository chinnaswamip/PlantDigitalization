using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using PlantDigitalization.Platform.Access;

namespace PlantDigitalization.Platform.Security;

public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>
/// Grants when the user holds the permission in at least one plant. Endpoints
/// that act on a specific plant or machine check the plant again themselves.
/// </summary>
public sealed class PermissionHandler(AccessService access) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.User.GetUserId() is not { } userId) return;
        if (context.User.HasClaim(AppClaimsPrincipalFactory.MustChangePasswordClaim, "true")) return;

        var profile = await access.GetAsync(userId);
        if (profile.Has(requirement.Permission)) context.Succeed(requirement);
    }
}

/// <summary>Builds "perm:xyz" policies on demand, so there is no list of policies to keep in sync.</summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : IAuthorizationPolicyProvider
{
    public const string Prefix = "perm:";
    private readonly DefaultAuthorizationPolicyProvider _fallback = new(options);

    public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => _fallback.GetDefaultPolicyAsync();
    public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => _fallback.GetFallbackPolicyAsync();

    public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(Prefix, StringComparison.Ordinal)) return _fallback.GetPolicyAsync(policyName);

        var policy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(policyName[Prefix.Length..]))
            .Build();
        return Task.FromResult<AuthorizationPolicy?>(policy);
    }
}

public static class PermissionExtensions
{
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(PermissionPolicyProvider.Prefix + permission);

    public static Guid? GetUserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public static string GetUserName(this ClaimsPrincipal user) => user.Identity?.Name ?? "";

    /// <summary>The person's name as shown on screen ("Gurpreet Singh"), or the sign-in name when there is none.</summary>
    public static string GetDisplayName(this ClaimsPrincipal user) =>
        user.FindFirst("pd:display_name")?.Value is { Length: > 0 } n ? n : user.GetUserName();

    public static string? GetClientIp(this HttpContext http) => http.Connection.RemoteIpAddress?.ToString();
}
