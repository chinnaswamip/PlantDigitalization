using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.CheckSheets.Endpoints;

/// <summary>
/// The module's API under /api/checksheets. Rules for every endpoint added here:
/// declare a permission (RequirePermission), read and change records only through
/// profile.ScopeFor(permission).Apply(query), audit changes with IAuditWriter, decide approvals with ApprovalGuard.
/// </summary>
public static class CheckSheetEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        // What the signed-in user can do here, and in which plants. The start page uses it until features arrive.
        api.MapGet("/overview", async (ICurrentAccess current, IOrganisationDirectory org, HttpContext http) =>
        {
            var profile = await current.GetAsync(http.RequestAborted);
            var plantIds = CheckSheetPermissions.All.SelectMany(p => profile.ScopeFor(p.Key).ReachablePlants).Distinct().ToList();
            var plants = await org.PlantsAsync(plantIds, http.RequestAborted);
            return Results.Ok(new
            {
                Plants = plants.Select(p => new { p.Id, p.Code, p.Name }),
                Can = CheckSheetPermissions.All.Where(p => profile.Has(p.Key)).Select(p => p.Key),
            });
        }).RequireAnyPermission(CheckSheetPermissions.All.Select(p => p.Key).ToArray());
    }
}
