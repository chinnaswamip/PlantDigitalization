using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PlantDigitalization.Modules.MachineMonitoring.Live;
using PlantDigitalization.Modules.Production.CheckSheets;
using PlantDigitalization.Modules.Production.Counts;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Modules.Production.Jobs;
using PlantDigitalization.Modules.Production.Oee;
using PlantDigitalization.Modules.Production.Orders;
using PlantDigitalization.Modules.Production.Sap;
using PlantDigitalization.Platform;

namespace PlantDigitalization.Modules.Production;

/// <summary>
/// Module 2, Production: part counts, shifts, OEE, downtime reasons, production orders and the SAP
/// S/4HANA exchange. Builds on Machine Monitoring's run and stop history.
/// </summary>
public static class ProductionModule
{
    public static IServiceCollection AddProductionModule(this IServiceCollection services, IConfiguration config, bool runIngestion)
    {
        services.Configure<SapOptions>(config.GetSection(SapOptions.SectionName));
        services.AddDbContext<ProductionDbContext>((sp, o) =>
            o.UsePlantDatabase(sp.GetRequiredService<NpgsqlDataSource>(), ProductionDbContext.Schema));

        services.AddScoped<TimelineLoader>();
        services.AddScoped<ProductionService>();
        services.AddScoped<CheckSheetService>();
        services.AddScoped<JobService>();
        services.AddHttpClient<SapClient>(c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddSingleton<SapSyncService>();
        services.AddHostedService(sp => sp.GetRequiredService<SapSyncService>());
        services.AddHostedService<OrderTracker>();

        if (runIngestion)
        {
            services.AddSingleton<CountIngestionService>();
            services.AddHostedService(sp => sp.GetRequiredService<CountIngestionService>());
            services.AddSingleton<INotificationHandler>(sp => sp.GetRequiredService<CountIngestionService>());
        }
        return services;
    }
}
