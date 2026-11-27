using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace PlantDigitalization.Demo;

/// <summary>Registers the demo pieces only when Demo:Enabled is true. A customer installation never turns it on.</summary>
public static class DemoModule
{
    public static IServiceCollection AddDemo(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<DemoOptions>(config.GetSection(DemoOptions.SectionName));
        if (!config.GetValue($"{DemoOptions.SectionName}:Enabled", false)) return services;
        services.AddSingleton<SapMockStore>();
        services.AddHostedService<MachineSimulator>();
        services.AddHostedService<CheckSheetSimulator>();
        services.AddHostedService<DemoFloorOperators>();
        return services;
    }

    public static async Task InitialiseDemoAsync(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<DemoOptions>>().Value.Enabled) return;
        using var scope = app.Services.CreateScope();
        await DemoSeeder.SeedAsync(scope.ServiceProvider);
        await DemoCheckSheets.EnsureAsync(scope.ServiceProvider);
        await DemoJobs.EnsureAsync(scope.ServiceProvider);
        await DemoPunjabi.EnsureAsync(scope.ServiceProvider);
    }

    public static void MapDemoEndpoints(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IOptions<DemoOptions>>().Value.Enabled) SapMockEndpoints.Map(app);
    }
}
