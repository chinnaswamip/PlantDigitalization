using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Portal;

namespace PlantDigitalization.Api.Startup;

/// <summary>
/// At start-up: applies migrations (when enabled) for the core and every module, records the registered modules
/// and their permissions, creates the first Super Admin on an empty database, and in Development seeds test users.
/// In production set Database:MigrateOnStartup to false and run migrations as the schema owner, so the
/// application's own database login needs no rights to change the schema.
/// </summary>
public static class DatabaseInitializer
{
    public static async Task InitialiseAsync(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var config = sp.GetRequiredService<IConfiguration>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
        var migrate = config.GetValue("Database:MigrateOnStartup", false);
        var catalog = sp.GetRequiredService<ModuleCatalog>();

        var db = sp.GetRequiredService<PlatformDbContext>();
        if (migrate) await db.Database.MigrateAsync();
        foreach (var module in catalog.Modules) await module.InitialiseAsync(sp, migrate, CancellationToken.None);
        if (migrate) log.LogInformation("Database migrations applied");

        var added = await ModuleRegistrySync.SyncAsync(db, catalog, sp.GetRequiredService<TimeProvider>(),
            activateNewModules: config.GetValue("Portal:ActivateNewModules", true));
        foreach (var key in added) log.LogInformation("Module '{Module}' registered", key);

        await EnsureSuperAdminAsync(sp, config, log);

        // Development, and the "Demo" environment of a demo server (which otherwise behaves like production)
        if ((app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Demo")) && config.GetValue("Seed:TestUsers", false))
            await DevSeed.SeedAsync(sp, config["Seed:Password"], log, config["Seed:PlantName"]);
    }

    private static async Task EnsureSuperAdminAsync(IServiceProvider sp, IConfiguration config, ILogger log)
    {
        var users = sp.GetRequiredService<UserManager<AppUser>>();
        if (await users.Users.AnyAsync()) return;

        var userName = config["Bootstrap:SuperAdmin:UserName"];
        var password = config["Bootstrap:SuperAdmin:Password"];
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
        {
            log.LogWarning("No users exist. Set Bootstrap:SuperAdmin:UserName and Bootstrap:SuperAdmin:Password (user secrets or environment) to create the first Super Admin.");
            return;
        }

        var now = DateTime.UtcNow;
        var user = new AppUser
        {
            UserName = userName, Email = userName.Contains('@') ? userName : null, DisplayName = "Super Administrator",
            EmailConfirmed = true, CreatedUtc = now, PasswordChangedUtc = now, MustChangePassword = true,
        };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            log.LogError("Could not create the bootstrap Super Admin: {Errors}", string.Join("; ", result.Errors.Select(e => e.Description)));
            return;
        }

        var db = sp.GetRequiredService<PlatformDbContext>();
        db.PortalUserRoles.Add(new UserRole { UserId = user.Id, RoleId = Roles.SuperAdminId, CreatedUtc = now });
        await db.SaveChangesAsync();
        log.LogWarning("Created bootstrap Super Admin '{User}'. The password must be changed at first sign-in.", userName);
    }
}
