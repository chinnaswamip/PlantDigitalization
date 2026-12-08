namespace PlantDigitalization.Platform.Portal;

/// <summary>A module in the launcher. Rows are written by the start-up sync from each module's manifest; admins change the display fields.</summary>
public sealed class PortalModule
{
    public string Key { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Description { get; set; } = "";
    public string Icon { get; set; } = "";
    public string Route { get; set; } = "";
    public int SortOrder { get; set; }
    /// <summary>Set by an administrator. An inactive module is hidden and its API refuses every call.</summary>
    public bool IsActive { get; set; }
    /// <summary>False when the module's code is no longer deployed. Its data and grants are kept.</summary>
    public bool IsInstalled { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>A permission as declared in code. Synced at start-up; never deleted, only retired.</summary>
public sealed class PermissionDefinition
{
    public string Key { get; set; } = "";
    /// <summary>The owning module's key; "platform" for core permissions.</summary>
    public string ModuleKey { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsRetired { get; set; }
}

/// <summary>A bundle of permissions. System roles are seeded and cannot be deleted; admins may add their own.</summary>
public sealed class Role
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsSystem { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Granted for all plants (Super Admin) rather than one plant.</summary>
    public bool IsGlobal { get; set; }
    /// <summary>
    /// Holders reach only the records their data-scope rules allow (an operator and their machines).
    /// With no rules they reach nothing in the modules this role covers.
    /// </summary>
    public bool RequiresDataScope { get; set; }
    /// <summary>Idle timeout for sessions of users holding this role; null uses the default. The strictest of a user's roles applies.</summary>
    public int? IdleTimeoutMinutes { get; set; }
    /// <summary>Absolute session lifetime; null uses the default.</summary>
    public int? AbsoluteTimeoutHours { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }

    public List<RolePermission> Permissions { get; set; } = new();
}

public sealed class RolePermission
{
    public Guid RoleId { get; set; }
    public string PermissionKey { get; set; } = "";
}

/// <summary>A role held by a user, for one plant or (global roles) for all plants.</summary>
public sealed class UserRole
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
    public Guid? PlantId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public Guid? CreatedBy { get; set; }

    public Role? Role { get; set; }
}

/// <summary>One row-level rule: within module <see cref="ModuleKey"/>, the user reaches records of this type and value.</summary>
public sealed class UserDataScope
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public string ModuleKey { get; set; } = "";
    public string ScopeType { get; set; } = "";
    /// <summary>An id or code; empty for "own".</summary>
    public string ScopeValue { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public Guid? CreatedBy { get; set; }
}

/// <summary>
/// A server-side sign-in session. The browser holds only a random key; this row holds its SHA-256 hash, the
/// encrypted authentication ticket and the expiry. Revoking the row ends the session at once.
/// </summary>
public sealed class UserSession
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public byte[] TokenHash { get; set; } = Array.Empty<byte>();
    public Guid UserId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public int IdleMinutes { get; set; }
    public DateTime IdleExpiresUtc { get; set; }
    public DateTime AbsoluteExpiresUtc { get; set; }
    public DateTime? RevokedUtc { get; set; }
    public string? RevokeReason { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public byte[] Ticket { get; set; } = Array.Empty<byte>();
}

/// <summary>Metadata of a file accepted by the shared upload service.</summary>
public sealed class StoredFile
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string ModuleKey { get; set; } = "";
    public string OriginalName { get; set; } = "";
    /// <summary>Random name on disk; never derived from the upload.</summary>
    public string StoredName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    public string ScanStatus { get; set; } = "";
    public Guid UploadedBy { get; set; }
    public DateTime UploadedUtc { get; set; }
}
