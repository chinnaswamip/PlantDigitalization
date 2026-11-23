using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using PlantDigitalization.Modules.MachineMonitoring.Access;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.MachineMonitoring.Health;
using PlantDigitalization.Modules.MachineMonitoring.Ingestion;
using PlantDigitalization.Modules.MachineMonitoring.Layouts;
using PlantDigitalization.Modules.MachineMonitoring.Live;
using PlantDigitalization.Modules.MachineMonitoring.Machines;
using PlantDigitalization.Modules.MachineMonitoring.Reports;
using PlantDigitalization.Platform;

namespace PlantDigitalization.Modules.MachineMonitoring;

public static class MachineMonitoringModule
{
    /// <summary>Data, options and the services both the API and the ingestion host need.</summary>
    public static IServiceCollection AddMachineMonitoringCore(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<MonitoringOptions>(config.GetSection(MonitoringOptions.SectionName));
        services.Configure<MqttOptions>(config.GetSection(MqttOptions.SectionName));
        services.Configure<IngestionOptions>(config.GetSection(IngestionOptions.SectionName));

        services.AddDbContext<MonitoringDbContext>((sp, o) =>
            o.UsePlantDatabase(sp.GetRequiredService<NpgsqlDataSource>(), MonitoringDbContext.Schema));

        services.TryAddSingleton<StateStore>();
        services.TryAddSingleton<PgNotificationListener>();
        services.AddHostedService(sp => sp.GetRequiredService<PgNotificationListener>());
        return services;
    }

    /// <summary>What the web API uses: queries, admin services and the live cache.</summary>
    public static IServiceCollection AddMachineMonitoringApi(this IServiceCollection services)
    {
        services.TryAddSingleton<LiveStateCache>();
        services.AddScoped<MachineAccessService>();
        services.AddScoped<ReportService>();
        services.AddScoped<LayoutService>();
        services.AddScoped<MachineAdminService>();
        services.AddScoped<HealthService>();
        return services;
    }

    /// <summary>MQTT ingestion and heartbeat retention. Runs in the ingestion Windows service, or in the API for small sites.</summary>
    public static IServiceCollection AddMachineIngestion(this IServiceCollection services)
    {
        services.TryAddSingleton<MqttIngestionService>();
        services.AddHostedService(sp => sp.GetRequiredService<MqttIngestionService>());
        services.AddSingleton<INotificationHandler>(sp => sp.GetRequiredService<MqttIngestionService>());
        services.AddHostedService<HeartbeatRetentionService>();
        return services;
    }
}
