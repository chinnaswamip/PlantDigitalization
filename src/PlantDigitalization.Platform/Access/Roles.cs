namespace PlantDigitalization.Platform.Access;

/// <summary>
/// System roles. Each bundles a fixed set of permissions. A user holds a role
/// for a scope: all plants for Super Admin, one plant for every other role.
/// </summary>
public static class Roles
{
    public const string SuperAdmin = "super-admin";
    public const string PlantAdmin = "plant-admin";
    public const string Supervisor = "supervisor";
    public const string Operator = "operator";

    public sealed record RoleDefinition(
        string Key,
        string Name,
        string Description,
        bool GlobalScope,
        bool SeesAllMachinesInScope,
        IReadOnlySet<string> Permissions);

    public static readonly IReadOnlyList<RoleDefinition> Definitions = new[]
    {
        new RoleDefinition(SuperAdmin, "Super Admin", "Full access to every plant and setting.",
            GlobalScope: true, SeesAllMachinesInScope: true,
            Permissions: new HashSet<string>(Access.Permissions.All)),

        new RoleDefinition(PlantAdmin, "Plant Admin", "Manages users, machines and layouts for one plant.",
            GlobalScope: false, SeesAllMachinesInScope: true,
            Permissions: new HashSet<string>
            {
                Access.Permissions.UsersManage, Access.Permissions.OrganisationManage, Access.Permissions.AuditView,
                Access.Permissions.FloorView, Access.Permissions.ReportsView, Access.Permissions.ReportsExport,
                Access.Permissions.HealthView, Access.Permissions.LayoutsManage, Access.Permissions.MachinesManage,
                Access.Permissions.ProductionView, Access.Permissions.DowntimeEdit, Access.Permissions.OrdersManage, Access.Permissions.IntegrationManage, Access.Permissions.ChecksFill, Access.Permissions.RejectsEnter
            }),

        new RoleDefinition(Supervisor, "Supervisor", "Monitors the plant and works with reports.",
            GlobalScope: false, SeesAllMachinesInScope: true,
            Permissions: new HashSet<string>
            {
                Access.Permissions.FloorView, Access.Permissions.ReportsView,
                Access.Permissions.ReportsExport, Access.Permissions.HealthView,
                Access.Permissions.ProductionView, Access.Permissions.DowntimeEdit, Access.Permissions.OrdersManage, Access.Permissions.ChecksFill, Access.Permissions.RejectsEnter
            }),

        new RoleDefinition(Operator, "Operator", "Sees the live status and output of the machines assigned to them and records stop reasons.",
            GlobalScope: false, SeesAllMachinesInScope: false,
            Permissions: new HashSet<string> { Access.Permissions.FloorView, Access.Permissions.ProductionView, Access.Permissions.DowntimeEdit, Access.Permissions.ChecksFill, Access.Permissions.RejectsEnter }),
    };

    public static RoleDefinition? Find(string key) =>
        Definitions.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));
}
