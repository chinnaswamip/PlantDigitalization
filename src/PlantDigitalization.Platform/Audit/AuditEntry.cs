namespace PlantDigitalization.Platform.Audit;

/// <summary>
/// One append-only audit record. Each row stores a hash of its own content and
/// of the previous row's hash, so removing or editing any row breaks the chain.
/// </summary>
public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTime TimestampUtc { get; set; }
    public Guid? UserId { get; set; }
    public string UserName { get; set; } = "";
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    public Guid? PlantId { get; set; }
    /// <summary>JSON with before/after values or other context.</summary>
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
    /// <summary>The module the action belongs to; null for core actions. Added with the portal (hash includes it when set).</summary>
    public string? ModuleKey { get; set; }
    public string? UserAgent { get; set; }
    public string? CorrelationId { get; set; }
    public string PreviousHash { get; set; } = "";
    public string Hash { get; set; } = "";
}

public static class AuditActions
{
    public const string SignIn = "auth.sign-in";
    public const string SignInFailed = "auth.sign-in-failed";
    public const string SignOut = "auth.sign-out";
    public const string SessionExpired = "auth.session-expired";
    public const string SessionRevoked = "auth.session-revoked";
    public const string PasswordChanged = "auth.password-changed";
    public const string PasswordResetRequested = "auth.password-reset-requested";
    public const string AccessDenied = "auth.access-denied";
    public const string RoleSaved = "access.role-saved";
    public const string RoleDeleted = "access.role-deleted";
    public const string ScopesSaved = "access.scopes-saved";
    public const string ModuleSaved = "portal.module-saved";
    public const string ModuleRegistered = "portal.module-registered";
    public const string FileUploaded = "files.uploaded";
    public const string FileRejected = "files.rejected";
    public const string LockedOut = "auth.locked-out";
    public const string UserCreated = "user.created";
    public const string UserUpdated = "user.updated";
    public const string UserPasswordReset = "user.password-reset";
    public const string UserDeactivated = "user.deactivated";
    public const string PlantSaved = "organisation.plant-saved";
    public const string LineSaved = "organisation.line-saved";
    public const string SectionSaved = "organisation.section-saved";
    public const string MachineSaved = "monitoring.machine-saved";
    public const string MachineDeleted = "monitoring.machine-deleted";
    public const string LayoutSaved = "monitoring.layout-saved";
    public const string LayoutDeleted = "monitoring.layout-deleted";
    public const string ReportExported = "monitoring.report-exported";
}
