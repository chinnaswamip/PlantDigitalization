namespace PlantDigitalization.Platform.Access;

/// <summary>
/// Every action the platform can authorise. Modules define their own. Pages,
/// buttons and API endpoints are gated on these, never on role names.
/// </summary>
public static class Permissions
{
    // Platform
    public const string UsersManage = "platform.users.manage";
    public const string OrganisationManage = "platform.organisation.manage";
    public const string AuditView = "platform.audit.view";

    // Machine Monitoring
    public const string FloorView = "monitoring.floor.view";
    public const string ReportsView = "monitoring.reports.view";
    public const string ReportsExport = "monitoring.reports.export";
    public const string HealthView = "monitoring.health.view";
    public const string LayoutsManage = "monitoring.layouts.manage";
    public const string MachinesManage = "monitoring.machines.manage";

    public static readonly IReadOnlyList<string> All = new[]
    {
        UsersManage, OrganisationManage, AuditView,
        FloorView, ReportsView, ReportsExport, HealthView, LayoutsManage, MachinesManage
    };
}
