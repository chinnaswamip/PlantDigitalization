using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using PlantDigitalization.Platform.Branding;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;

namespace PlantDigitalization.Platform.Portal;

/// <summary>Modules' DbContexts share the platform's connection and conventions.</summary>
public sealed class PlantModuleDatabase(NpgsqlDataSource dataSource) : IModuleDatabase
{
    public void Configure(DbContextOptionsBuilder options, string schema) => options.UsePlantDatabase(dataSource, schema);
}

public sealed class OrganisationDirectory(PlatformDbContext db) : IOrganisationDirectory
{
    public async Task<PlantInfo?> FindPlantAsync(Guid plantId, CancellationToken ct = default) =>
        await db.Plants.AsNoTracking().Where(p => p.Id == plantId)
            .Select(p => new PlantInfo(p.Id, p.Code, p.Name, p.TimeZone)).FirstOrDefaultAsync(ct);

    public async Task<PlantInfo?> FindPlantByCodeAsync(string code, CancellationToken ct = default) =>
        await db.Plants.AsNoTracking().Where(p => p.Code == code)
            .Select(p => new PlantInfo(p.Id, p.Code, p.Name, p.TimeZone)).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<PlantInfo>> PlantsAsync(IReadOnlyCollection<Guid> plantIds, CancellationToken ct = default) =>
        await db.Plants.AsNoTracking().Where(p => plantIds.Contains(p.Id)).OrderBy(p => p.Name)
            .Select(p => new PlantInfo(p.Id, p.Code, p.Name, p.TimeZone)).ToListAsync(ct);

    public async Task<IReadOnlyList<SectionInfo>> SectionsAsync(IReadOnlyCollection<Guid> plantIds, CancellationToken ct = default) =>
        await db.Sections.AsNoTracking().Where(s => plantIds.Contains(s.PlantId)).OrderBy(s => s.SortOrder)
            .Select(s => new SectionInfo(s.Id, s.PlantId, s.Name)).ToListAsync(ct);

    public async Task<IReadOnlyList<LineInfo>> LinesAsync(IReadOnlyCollection<Guid> plantIds, CancellationToken ct = default) =>
        await db.Lines.AsNoTracking().Where(l => plantIds.Contains(l.Section!.PlantId)).OrderBy(l => l.SortOrder)
            .Select(l => new LineInfo(l.Id, l.Section!.PlantId, l.SectionId, l.Code, l.Name)).ToListAsync(ct);
}

public sealed class UserDirectory(PlatformDbContext db) : IUserDirectory
{
    public async Task<IReadOnlyList<UserInfo>> FindAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default) =>
        await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new UserInfo(u.Id, u.UserName ?? "", u.DisplayName, u.IsActive, u.Email)).ToListAsync(ct);

    public async Task<IReadOnlyList<UserInfo>> WithPermissionAsync(string permission, Guid plantId, CancellationToken ct = default)
    {
        var ids = await db.PortalUserRoles.AsNoTracking()
            .Where(ur => ur.Role!.IsActive && (ur.PlantId == plantId || ur.PlantId == null)
                && (ur.Role.Key == Access.Roles.SuperAdmin || ur.Role.Permissions.Any(p => p.PermissionKey == permission)))
            .Select(ur => ur.UserId).Distinct().ToListAsync(ct);
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.IsActive).OrderBy(u => u.DisplayName)
            .Select(u => new UserInfo(u.Id, u.UserName ?? "", u.DisplayName, u.IsActive, u.Email)).ToListAsync(ct);
    }
}

public sealed class BrandingProvider(IOptions<BrandingOptions> options) : IBrandingProvider
{
    public BrandingInfo Current => new(options.Value.ProductName, options.Value.Customer.Name, options.Value.Vendor.FullName);
}
