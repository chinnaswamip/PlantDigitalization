namespace PlantDigitalization.Platform.Organisation;

/// <summary>ISA-95 site. The main access boundary: users hold roles per plant.</summary>
public sealed class Plant
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>IANA time zone, for example "Asia/Kolkata". Reports use the plant's own calendar day.</summary>
    public string TimeZone { get; set; } = "Asia/Kolkata";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedUtc { get; set; }

    public List<Section> Sections { get; set; } = new();

    public TimeZoneInfo ResolveTimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(TimeZone); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
        catch (InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
    }
}

/// <summary>ISA-95 area, for example "Dyeing" or "Final Assembly".</summary>
public sealed class Section
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PlantId { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }

    public Plant? Plant { get; set; }
    public List<Line> Lines { get; set; } = new();
}

/// <summary>ISA-95 work centre or production line.</summary>
public sealed class Line
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid SectionId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }

    public Section? Section { get; set; }
}
