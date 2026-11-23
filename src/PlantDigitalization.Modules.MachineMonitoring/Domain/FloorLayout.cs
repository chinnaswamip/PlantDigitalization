namespace PlantDigitalization.Modules.MachineMonitoring.Domain;

/// <summary>
/// An admin-defined board: a grid of rows and columns that mirrors how machines
/// stand on the floor. A plant can have several (one per hall, line or wall screen).
/// </summary>
public sealed class FloorLayout
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PlantId { get; set; }
    public string Name { get; set; } = "";
    public int Rows { get; set; } = 4;
    public int Columns { get; set; } = 10;
    public int SortOrder { get; set; }
    public bool IsDefault { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public Guid? UpdatedBy { get; set; }
    /// <summary>Optimistic concurrency, so two admins editing at once cannot silently overwrite each other.</summary>
    public uint Version { get; set; }

    public List<FloorLayoutCell> Cells { get; set; } = new();
}

/// <summary>One occupied grid position: a machine, or a text label such as an aisle name.</summary>
public sealed class FloorLayoutCell
{
    public Guid LayoutId { get; set; }
    /// <summary>Zero-based.</summary>
    public int Row { get; set; }
    /// <summary>Zero-based.</summary>
    public int Column { get; set; }
    public Guid? MachineId { get; set; }
    public string? Label { get; set; }
}
