using Microsoft.AspNetCore.Identity;

namespace PlantDigitalization.Platform.Identity;

public sealed class AppUser : IdentityUser<Guid>
{
    public AppUser() => Id = Guid.CreateVersion7();

    public string DisplayName { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public string PreferredLanguage { get; set; } = "en";
    public DateTime CreatedUtc { get; set; }
    public DateTime? LastSignInUtc { get; set; }
    /// <summary>Set when an admin creates the user or resets the password; cleared when the user chooses their own.</summary>
    public bool MustChangePassword { get; set; }
    public DateTime? PasswordChangedUtc { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime? UpdatedUtc { get; set; }
    public Guid? UpdatedBy { get; set; }
    public DateTime? DeactivatedUtc { get; set; }
}
