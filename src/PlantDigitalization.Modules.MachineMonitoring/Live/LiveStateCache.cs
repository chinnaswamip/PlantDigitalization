using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Engine;

namespace PlantDigitalization.Modules.MachineMonitoring.Live;

/// <summary>
/// The API's in-memory copy of every machine's live state, seeded from the
/// database at start-up and kept current by notifications from ingestion.
/// Offline is re-evaluated against the clock on every read, so the board is
/// right in the seconds between ingestion ticks.
/// </summary>
public sealed class LiveStateCache(IOptions<MonitoringOptions> options, TimeProvider clock)
{
    private readonly ConcurrentDictionary<Guid, MachineStateMessage> _states = new();

    public void Seed(IEnumerable<MachineState> states)
    {
        // Through Update, so a reseed can never replace a newer live message with an older row.
        foreach (var s in states) Update(MachineStateMessage.From(s));
    }

    /// <summary>Returns false when the message is older than what is already held.</summary>
    public bool Update(MachineStateMessage message)
    {
        var accepted = true;
        _states.AddOrUpdate(message.MachineId, message, (_, current) =>
        {
            if (current.LastSeenUtc is { } held && message.LastSeenUtc is { } incoming && incoming < held && message.Status == current.Status)
            {
                accepted = false;
                return current;
            }
            return message;
        });
        return accepted;
    }

    public void Remove(Guid machineId) => _states.TryRemove(machineId, out _);

    public MachineStateMessage Get(Guid machineId)
    {
        var message = _states.TryGetValue(machineId, out var m) ? m : MachineStateMessage.NeverSeen(machineId);
        return ApplyClock(message);
    }

    public string StatusOf(Guid machineId) => Get(machineId).Status;

    private MachineStateMessage ApplyClock(MachineStateMessage m)
    {
        if (m.IsOffline) return m;
        var now = clock.GetUtcNow().UtcDateTime;
        if (m.LastSeenUtc is { } seen && now - seen <= options.Value.OfflineThreshold) return m;
        return m with { IsOffline = true, Status = MachineStatuses.Offline, StatusSinceUtc = m.LastSeenUtc ?? m.StatusSinceUtc };
    }
}
