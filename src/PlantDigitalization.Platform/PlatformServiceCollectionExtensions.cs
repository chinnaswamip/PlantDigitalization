using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Data;

namespace PlantDigitalization.Platform;

public static class PlatformServiceCollectionExtensions
{
    public const string ConnectionStringName = "PlantDigitalization";

    public static string GetRequiredConnectionString(this IConfiguration config) =>
        config.GetConnectionString(ConnectionStringName) is { Length: > 0 } cs
            ? cs
            : throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is not set. Provide it through user secrets (development), " +
                "an environment variable ConnectionStrings__PlantDigitalization, or the protected secrets file (production).");

    /// <summary>Configures an EF Core context the way every module context is configured.</summary>
    public static void UsePlantDatabase(this DbContextOptionsBuilder options, NpgsqlDataSource dataSource, string schema) =>
        options
            // No automatic retry: several operations use explicit transactions, which a retrying strategy rejects.
            .UseNpgsql(dataSource, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", schema))
            .UseSnakeCaseNamingConvention();

    /// <summary>Registers the shared data source plus the platform context and core services.</summary>
    public static IServiceCollection AddPlatformCore(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(config.GetRequiredConnectionString()).Build());
        services.AddDbContext<PlatformDbContext>((sp, o) =>
            o.UsePlantDatabase(sp.GetRequiredService<NpgsqlDataSource>(), PlatformDbContext.Schema));

        services.AddMemoryCache();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<AccessService>();
        services.AddScoped<AuditService>();
        return services;
    }
}
