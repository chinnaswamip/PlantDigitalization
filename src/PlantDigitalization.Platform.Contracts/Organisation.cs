using Microsoft.EntityFrameworkCore;

namespace PlantDigitalization.Platform.Contracts;

/// <summary>A plant as modules see it.</summary>
public sealed record PlantInfo(Guid Id, string Code, string Name, string TimeZone)
{
    public TimeZoneInfo ResolveTimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(TimeZone); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
        catch (InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
    }
}

public sealed record SectionInfo(Guid Id, Guid PlantId, string Name);

public sealed record LineInfo(Guid Id, Guid PlantId, Guid SectionId, string Code, string Name);

/// <summary>Read access to the core's plants, sections and lines.</summary>
public interface IOrganisationDirectory
{
    Task<PlantInfo?> FindPlantAsync(Guid plantId, CancellationToken ct = default);
    Task<IReadOnlyList<PlantInfo>> PlantsAsync(IReadOnlyCollection<Guid> plantIds, CancellationToken ct = default);
    Task<IReadOnlyList<SectionInfo>> SectionsAsync(IReadOnlyCollection<Guid> plantIds, CancellationToken ct = default);
    Task<IReadOnlyList<LineInfo>> LinesAsync(IReadOnlyCollection<Guid> plantIds, CancellationToken ct = default);
}

/// <summary>Names for headers of exported files.</summary>
public sealed record BrandingInfo(string ProductName, string CustomerName, string VendorFullName);

public interface IBrandingProvider
{
    BrandingInfo Current { get; }
}

/// <summary>
/// Configures a module's DbContext the way the platform does (shared connection, snake_case names, migrations
/// history inside the module's own schema). A separately hosted module gets its own connection string here.
/// </summary>
public interface IModuleDatabase
{
    void Configure(DbContextOptionsBuilder options, string schema);
}
