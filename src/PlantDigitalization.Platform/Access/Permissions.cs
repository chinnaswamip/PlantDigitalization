using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Platform.Access;

/// <summary>
/// The core's own permissions (Administration). Each module declares its own in its manifest
/// (<see cref="IPortalModule.Permissions"/>). Pages, buttons and endpoints are gated on permissions, never on role names.
/// </summary>
public static class Permissions
{
    public const string ModuleKey = "platform";

    public const string UsersManage = "platform.users.manage";
    public const string RolesManage = "platform.roles.manage";
    public const string ScopesManage = "platform.scopes.manage";
    public const string ModulesManage = "platform.modules.manage";
    public const string SessionsManage = "platform.sessions.manage";
    public const string OrganisationManage = "platform.organisation.manage";
    public const string AuditView = "platform.audit.view";

    public static readonly IReadOnlyList<PermissionInfo> Core = new[]
    {
        new PermissionInfo(UsersManage, "Manage users", "Create and deactivate users, reset passwords, grant roles"),
        new PermissionInfo(RolesManage, "Manage roles", "Create and change roles, their permissions and session timeouts"),
        new PermissionInfo(ScopesManage, "Manage data scope", "Limit which records a user reaches in each module"),
        new PermissionInfo(ModulesManage, "Manage modules", "Activate, deactivate, rename and order modules"),
        new PermissionInfo(SessionsManage, "Manage sessions", "See and end users' sign-in sessions"),
        new PermissionInfo(OrganisationManage, "Manage organisation", "Plants, sections and lines"),
        new PermissionInfo(AuditView, "View audit log", "Read the audit log and check its integrity"),
    };
}
