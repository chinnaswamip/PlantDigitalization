using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.MachineMonitoring.Access;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Ingestion;
using PlantDigitalization.Modules.MachineMonitoring.Live;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Api.Live;

/// <summary>
/// Live updates for the floor board. On connect the user joins one group per
/// machine they may see, so the server never sends a machine's status to
/// someone who is not allowed to see it.
/// </summary>
[Authorize]
public sealed class MonitoringHub(AccessService access, MachineAccessService machines) : Hub
{
    public static string MachineGroup(Guid id) => $"m:{id:N}";
    public static string PlantGroup(Guid id) => $"p:{id:N}";

    public override async Task OnConnectedAsync()
    {
        await JoinGroupsAsync();
        await base.OnConnectedAsync();
    }

    /// <summary>Called by the client after a board or machine change, to pick up newly visible machines.</summary>
    public Task Refresh() => JoinGroupsAsync();

    private async Task JoinGroupsAsync()
    {
        if (Context.User?.GetUserId() is not { } userId) { Context.Abort(); return; }

        access.Invalidate(userId);
        var profile = await access.GetAsync(userId, Context.ConnectionAborted);
        foreach (var plantId in profile.PlantsWith(MonitoringPermissions.FloorView))
            await Groups.AddToGroupAsync(Context.ConnectionId, PlantGroup(plantId), Context.ConnectionAborted);

        foreach (var m in await machines.VisibleMachinesAsync(profile, MonitoringPermissions.FloorView, ct: Context.ConnectionAborted))
            await Groups.AddToGroupAsync(Context.ConnectionId, MachineGroup(m.Id), Context.ConnectionAborted);
    }
}

/// <summary>Forwards committed machine state from ingestion to the screens allowed to see it.</summary>
public sealed class MachineStateBroadcaster(LiveStateCache cache, IHubContext<MonitoringHub> hub, ILogger<MachineStateBroadcaster> logger)
    : INotificationHandler
{
    public string Channel => NotificationChannels.MachineState;

    public async Task HandleAsync(string payload, CancellationToken ct)
    {
        var message = JsonSerializer.Deserialize<MachineStateMessage>(payload, StateStore.JsonOptions);
        if (message is null) { logger.LogWarning("Unreadable machine state notification"); return; }
        if (!cache.Update(message)) return;
        await hub.Clients.Group(MonitoringHub.MachineGroup(message.MachineId)).SendAsync("machineState", cache.Get(message.MachineId), ct);
    }
}

/// <summary>Tells open boards that a layout or the machine list changed, so they refetch.</summary>
public sealed class ConfigBroadcaster(IHubContext<MonitoringHub> hub, LiveStateSeeder seeder) : INotificationHandler
{
    public string Channel => NotificationChannels.MonitoringConfig;

    public async Task HandleAsync(string payload, CancellationToken ct)
    {
        if (payload.StartsWith("layouts:", StringComparison.Ordinal) && Guid.TryParseExact(payload["layouts:".Length..], "N", out var plantId))
            await hub.Clients.Group(MonitoringHub.PlantGroup(plantId)).SendAsync("layoutsChanged", plantId, ct);
        else if (payload == NotificationChannels.MachinesChanged)
        {
            // New or imported machines bring stored states the cache has not seen yet.
            await seeder.StartAsync(ct);
            await hub.Clients.All.SendAsync("machinesChanged", ct);
        }
    }
}

/// <summary>Seeds the live cache at start-up, and again after the notification connection drops, in case anything was missed.</summary>
public sealed class LiveStateSeeder(IServiceScopeFactory scopes, LiveStateCache cache, IHubContext<MonitoringHub> hub, ILogger<LiveStateSeeder> logger)
    : IHostedService, INotificationResync
{
    public Task StartAsync(CancellationToken ct) => SeedAsync(ct);
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    public async Task ResyncAsync(CancellationToken ct)
    {
        await SeedAsync(ct);
        await hub.Clients.All.SendAsync("resync", ct);
    }

    private async Task SeedAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MonitoringDbContext>();
            var states = await db.States.AsNoTracking().ToListAsync(ct);
            cache.Seed(states);
            logger.LogInformation("Live cache seeded with {Count} machine states", states.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The database may still be migrating on first start; notifications will fill the cache.
            logger.LogWarning(ex, "Could not seed the live cache");
        }
    }
}
