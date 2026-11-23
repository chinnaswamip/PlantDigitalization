using PlantDigitalization.Modules.MachineMonitoring;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Security;

namespace PlantDigitalization.Api.Endpoints;

internal static class EndpointHelpers
{
    public static async Task<AccessProfile> ProfileAsync(this HttpContext http)
    {
        var access = http.RequestServices.GetRequiredService<AccessService>();
        return http.User.GetUserId() is { } id ? await access.GetAsync(id, http.RequestAborted) : AccessProfile.Anonymous;
    }

    public static AuditContext Audit(this HttpContext http) =>
        new(http.User.GetUserId(), http.User.GetUserName(), http.GetClientIp());

    /// <summary>403 unless the user holds the permission in this specific plant.</summary>
    public static IResult? RequirePlant(this AccessProfile profile, string permission, Guid plantId) =>
        profile.Has(permission, plantId) ? null : Results.Problem(statusCode: 403, title: "You do not have access to this plant.");

    public static IResult ToResult<T>(this ServiceResult<T> r, Func<T, object> map) =>
        r.NotFound ? Results.NotFound()
        : r.Conflict ? Results.Problem(statusCode: 409, title: "Someone else saved this in the meantime. Reload and try again.")
        : r.Errors.Count > 0 ? Results.ValidationProblem(r.Errors)
        : Results.Ok(map(r.Value!));
}
