using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Layouts;
using PlantDigitalization.Platform.Audit;

namespace PlantDigitalization.Tests;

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
