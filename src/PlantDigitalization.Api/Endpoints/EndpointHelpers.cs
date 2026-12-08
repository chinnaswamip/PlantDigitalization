using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Portal;

namespace PlantDigitalization.Api.Endpoints;

internal static class EndpointHelpers
{
    public static async Task<AccessProfile> ProfileAsync(this HttpContext http)
    {
        var access = http.RequestServices.GetRequiredService<AccessService>();
        return http.User.GetUserId() is { } id ? await access.GetAsync(id, http.RequestAborted) : AccessProfile.Anonymous;
    }

    public static AuditContext Audit(this HttpContext http) => RequestAuditWriter.AuditContextOf(http);
}
