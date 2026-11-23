namespace PlantDigitalization.Platform.Access;

/// <summary>A role held by a user for a scope. PlantId is null only for global roles.</summary>
public sealed class UserRoleAssignment
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public string RoleKey { get; set; } = "";
    public Guid? PlantId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public Guid? CreatedBy { get; set; }
}
