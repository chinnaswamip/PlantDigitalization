using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.Production.Data;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Identity;

namespace PlantDigitalization.Api.Startup;

/// <summary>
/// Applies migrations (when enabled) and creates the first Super Admin on an
/// empty database from the Bootstrap settings. The bootstrap password belongs in
/// user secrets or the protected secrets file, and must be changed at first sign-in.
/// </summary>
public static class DatabaseInitializer
{
    public static async Task InitialiseAsync(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var config = sp.GetRequiredService<IConfiguration>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");

        if (config.GetValue("Database:MigrateOnStartup", false))
        {
            await sp.GetRequiredService<PlatformDbContext>().Database.MigrateAsync();
            await sp.GetRequiredService<MonitoringDbContext>().Database.MigrateAsync();
            await sp.GetRequiredService<ProductionDbContext>().Database.MigrateAsync();
            log.LogInformation("Database migrations applied");
        }

        var users = sp.GetRequiredService<UserManager<AppUser>>();
        if (await users.Users.AnyAsync()) return;

        var userName = config["Bootstrap:SuperAdmin:UserName"];
        var password = config["Bootstrap:SuperAdmin:Password"];
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
        {
            log.LogWarning("No users exist. Set Bootstrap:SuperAdmin:UserName and Bootstrap:SuperAdmin:Password (user secrets) to create the first Super Admin, or run the MongoDB import tool.");
            return;
        }

        var user = new AppUser
        {
            UserName = userName, Email = userName.Contains('@') ? userName : null, DisplayName = "Super Administrator",
            EmailConfirmed = true, CreatedUtc = DateTime.UtcNow, MustChangePassword = true,
        };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            log.LogError("Could not create the bootstrap Super Admin: {Errors}", string.Join("; ", result.Errors.Select(e => e.Description)));
            return;
        }

        var db = sp.GetRequiredService<PlatformDbContext>();
        db.RoleAssignments.Add(new UserRoleAssignment { UserId = user.Id, RoleKey = Roles.SuperAdmin, CreatedUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
        log.LogWarning("Created bootstrap Super Admin '{User}'. The password must be changed at first sign-in.", userName);
    }
}
