using Microsoft.EntityFrameworkCore;

namespace PlantDigitalization.Modules.CheckSheets.Data;

/// <summary>
/// The module's own tables, in schema "checksheets". Empty until the first feature; add entities here, then:
/// <code>
/// dotnet ef migrations add Initial --project src/PlantDigitalization.Modules.CheckSheets --startup-project src/PlantDigitalization.Api --context CheckSheetsDbContext --output-dir Data/Migrations
/// </code>
/// Records that users reach implement <c>IPlantOwned</c> (and <c>ILineOwned</c> / <c>ISectionOwned</c> /
/// <c>IOwnedByUser</c> where they apply), so <c>DataScope.Apply</c> can filter them.
/// </summary>
public sealed class CheckSheetsDbContext(DbContextOptions<CheckSheetsDbContext> options) : DbContext(options)
{
    public const string Schema = CheckSheetsModule.Key;

    protected override void OnModelCreating(ModelBuilder b) => b.HasDefaultSchema(Schema);
}
