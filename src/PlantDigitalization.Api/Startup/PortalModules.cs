using PlantDigitalization.Modules.Sample;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Portal;

namespace PlantDigitalization.Api.Startup;

public static class PortalModules
{
    /// <summary>
    /// Modules switched on by configuration. The Sample module is the reference for building new modules and the
    /// test bed for scope, approval and upload rules; it is off unless Portal:SampleModule is true.
    /// </summary>
    public static IEnumerable<IPortalModule> Optional(IConfiguration config)
    {
        if (config.GetValue("Portal:SampleModule", false)) yield return new SampleModule();
    }

    /// <summary>
    /// Maps each module's API under /api/&lt;key&gt;. The group requires a signed-in user who may open the module
    /// (it is active, and they hold one of its permissions); each endpoint still declares its own permission.
    /// </summary>
    public static void MapPortalModules(this WebApplication app)
    {
        foreach (var module in app.Services.GetRequiredService<ModuleCatalog>().Modules)
        {
            var key = module.Info.Key;
            var group = app.MapGroup("/api/" + key)
                .RequireAuthorization()
                .AddEndpointFilter(async (ctx, next) =>
                {
                    var profile = await ctx.HttpContext.RequestServices.GetRequiredService<ICurrentAccess>().GetAsync(ctx.HttpContext.RequestAborted);
                    return profile.HasModule(key)
                        ? await next(ctx)
                        : Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "You do not have access to this module.");
                })
                .AddEndpointFilter<ValidationFilter>()
                .WithTags(key);
            module.MapEndpoints(group);
        }
    }
}
