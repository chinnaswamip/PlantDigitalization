namespace PlantDigitalization.Platform.Access;

/// <summary>
/// The system roles. Since the portal, roles and their permissions live in the database (seeded by the
/// PortalCore migration); only the keys and fixed ids are kept here for code that must recognise them.
/// </summary>
public static class Roles
{
    public const string SuperAdmin = "super-admin";
    public const string PlantAdmin = "plant-admin";
    public const string Supervisor = "supervisor";
    public const string Operator = "operator";

    public static readonly Guid SuperAdminId = new("0193a000-0000-7000-8000-000000000001");
    public static readonly Guid PlantAdminId = new("0193a000-0000-7000-8000-000000000002");
    public static readonly Guid SupervisorId = new("0193a000-0000-7000-8000-000000000003");
    public static readonly Guid OperatorId = new("0193a000-0000-7000-8000-000000000004");
}
