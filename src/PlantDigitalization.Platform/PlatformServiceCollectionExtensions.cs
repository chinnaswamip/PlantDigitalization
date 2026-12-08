using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Files;
using PlantDigitalization.Platform.Portal;
using PlantDigitalization.Platform.Security;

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

        if (!services.Any(d => d.ServiceType == typeof(ModuleCatalog))) services.AddSingleton(new ModuleCatalog());
        services.AddMemoryCache();
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();
        services.AddScoped<AccessService>();
        services.AddScoped<AuditService>();
        services.AddScoped<PortalService>();
        services.AddScoped<SessionService>();
        services.AddScoped<ICurrentAccess, CurrentAccess>();
        services.AddScoped<IAuditWriter, RequestAuditWriter>();
        services.TryAddSingleton<ISecondFactor, NoSecondFactor>();
        services.AddSingleton<IModuleDatabase, PlantModuleDatabase>();
        services.AddScoped<IOrganisationDirectory, OrganisationDirectory>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.Configure<Branding.BrandingOptions>(config.GetSection(Branding.BrandingOptions.SectionName));
        services.AddSingleton<IBrandingProvider, BrandingProvider>();

        services.Configure<AuthSessionOptions>(config.GetSection(AuthSessionOptions.SectionName));
        services.Configure<StorageOptions>(config.GetSection(StorageOptions.SectionName));
        services.TryAddSingleton<IFileScanner, NoFileScanner>();
        services.AddScoped<ISecureUploadService, SecureUploadService>();
        services.AddSingleton<ISafeSpreadsheetReader, SafeSpreadsheetReader>();

        services.Configure<Email.EmailOptions>(config.GetSection(Email.EmailOptions.SectionName));
        services.AddScoped<IEmailQueue, Email.EmailQueue>();
        services.AddHttpClient(Email.EmailTransport.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(30));
        services.TryAddSingleton<Email.IEmailTransport, Email.EmailTransport>();
        return services;
    }

    /// <summary>Runs the background email sender in this process (the API host).</summary>
    public static IServiceCollection AddEmailDispatcher(this IServiceCollection services)
    {
        services.AddSingleton<Email.EmailDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<Email.EmailDispatcher>());
        return services;
    }

    /// <summary>
    /// Registers a module: its manifest joins the catalogue and its services are added. The host calls this once
    /// per module; endpoints are mapped later by <c>MapPortalModules</c>.
    /// </summary>
    public static IServiceCollection AddPortalModule(this IServiceCollection services, IPortalModule module, IConfiguration config)
    {
        var catalog = services.FirstOrDefault(d => d.ServiceType == typeof(ModuleCatalog))?.ImplementationInstance as ModuleCatalog;
        if (catalog is null)
        {
            catalog = new ModuleCatalog();
            services.AddSingleton(catalog);
        }
        catalog.Add(module);
        services.AddSingleton(module);
        module.AddServices(services, config);
        return services;
    }
}
