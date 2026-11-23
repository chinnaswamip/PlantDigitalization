using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using PlantDigitalization.Platform.Identity;

namespace PlantDigitalization.Platform.Security;

/// <summary>
/// Adds a claim while the user still has to replace an admin-set password. The
/// permission handler refuses every protected endpoint until it is gone, so the
/// rule holds even if a client ignores the change-password screen.
/// </summary>
public sealed class AppClaimsPrincipalFactory(UserManager<AppUser> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser>(users, options)
{
    public const string MustChangePasswordClaim = "pd:must_change_password";

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        if (!string.IsNullOrWhiteSpace(user.DisplayName)) identity.AddClaim(new Claim("pd:display_name", user.DisplayName));
        if (user.MustChangePassword) identity.AddClaim(new Claim(MustChangePasswordClaim, "true"));
        return identity;
    }
}
