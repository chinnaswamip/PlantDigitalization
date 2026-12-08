using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Platform.Security;

public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>
/// Grants when the user holds the permission in at least one plant. Endpoints that act on a record then load it
/// through the permission's data scope, so a record outside the user's plants or scope is never reached.
/// </summary>
public sealed class PermissionHandler(AccessService access) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.User.GetUserId() is not { } userId) return;
        if (context.User.HasClaim(AppClaimsPrincipalFactory.MustChangePasswordClaim, "true")) return;

        var profile = await access.GetAsync(userId);
        // "a|b" means any of them (see RequireAnyPermission).
        if (requirement.Permission.Split('|').Any(profile.Has)) context.Succeed(requirement);
    }
}

/// <summary>Builds "perm:xyz" policies on demand, so there is no list of policies to keep in sync.</summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : IAuthorizationPolicyProvider
{
    public const string Prefix = PermissionEndpointExtensions.PolicyPrefix;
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
