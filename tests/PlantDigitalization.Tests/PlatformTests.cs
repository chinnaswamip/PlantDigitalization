using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Layouts;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;

namespace PlantDigitalization.Tests;

public class AccessTests
{
    private static readonly Guid PlantA = Guid.NewGuid();
    private static readonly Guid PlantB = Guid.NewGuid();
    private static readonly Guid User = Guid.NewGuid();

    private static UserRoleAssignment A(string role, Guid? plant) => new() { UserId = User, RoleKey = role, PlantId = plant };

    [Fact]
    public void Super_admin_gets_every_active_plant_with_every_permission()
    {
        var p = AccessService.Build(User, "su", new[] { A(Roles.SuperAdmin, null) }, new[] { PlantA, PlantB });
        Assert.True(p.IsSuperAdmin);
        Assert.Equal(2, p.Plants.Count);
        Assert.All(Permissions.All, perm => Assert.True(p.Has(perm, PlantB)));
    }

    [Fact]
    public void Operator_sees_only_assigned_machines_and_cannot_manage()
    {
        var p = AccessService.Build(User, "op", new[] { A(Roles.Operator, PlantA) }, new[] { PlantA });
        var grant = Assert.Single(p.Plants);
        Assert.False(grant.SeesAllMachines);
        Assert.True(p.Has(Permissions.FloorView, PlantA));
        Assert.False(p.Has(Permissions.ReportsView));
        Assert.False(p.Has(Permissions.UsersManage));
    }

    [Fact]
    public void Roles_are_per_plant()
    {
        var p = AccessService.Build(User, "mix", new[] { A(Roles.PlantAdmin, PlantA), A(Roles.Operator, PlantB) }, new[] { PlantA, PlantB });
        Assert.True(p.Has(Permissions.LayoutsManage, PlantA));
        Assert.False(p.Has(Permissions.LayoutsManage, PlantB));
        Assert.True(p.For(PlantA)!.SeesAllMachines);
        Assert.False(p.For(PlantB)!.SeesAllMachines);
    }

    [Fact]
    public void Inactive_plants_grant_nothing()
    {
        var p = AccessService.Build(User, "x", new[] { A(Roles.Supervisor, PlantA) }, new[] { PlantB });
        Assert.Empty(p.Plants);
    }
}

public class AuditHashTests
{
    private static AuditEntry Entry(string prev) => new()
    {
        TimestampUtc = new DateTime(2026, 10, 14, 10, 0, 0, DateTimeKind.Utc), UserId = Guid.Empty, UserName = "admin",
        Action = AuditActions.LayoutSaved, EntityType = "layout", EntityId = "1", Details = "{\"rows\":4}", PreviousHash = prev,
    };

    [Fact]
    public void Hash_is_stable_and_chains_to_the_previous_row()
    {
        var first = Entry("");
        first.Hash = AuditService.ComputeHash(first);
        var second = Entry(first.Hash);

        Assert.Equal(first.Hash, AuditService.ComputeHash(Entry("")));
        Assert.NotEqual(first.Hash, AuditService.ComputeHash(second));
        Assert.Equal(64, first.Hash.Length);
    }

    [Fact]
    public void Any_edit_changes_the_hash()
    {
        var e = Entry("");
        var original = AuditService.ComputeHash(e);
        e.Details = "{\"rows\":5}";
        Assert.NotEqual(original, AuditService.ComputeHash(e));
    }
}

public class LayoutDefaultTests
{
    [Fact]
    public void Default_board_places_machines_ten_to_a_row_in_sort_order()
    {
        var plant = Guid.NewGuid();
        var machines = Enumerable.Range(1, 23).Select(i => new Machine { PlantId = plant, MachineNumber = i, SortOrder = 24 - i }).ToList();
        var input = LayoutService.DefaultFor(plant, machines);

        Assert.Equal(3, input.Rows);
        Assert.Equal(10, input.Columns);
        Assert.Equal(23, input.Cells.Count);
        Assert.Equal(machines.Single(m => m.MachineNumber == 23).Id, input.Cells[0].MachineId);
    }
}
