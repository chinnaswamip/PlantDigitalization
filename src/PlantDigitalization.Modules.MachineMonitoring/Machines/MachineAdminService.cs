using Microsoft.EntityFrameworkCore;
using Npgsql;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Live;

namespace PlantDigitalization.Modules.MachineMonitoring.Machines;

/// <summary>One lamp as set up on the machine form, top lamp first.</summary>
public sealed record LampInput(string Color, string Signal, string? Topic);

public sealed record MachineInput(
    Guid? Id, Guid PlantId, Guid? LineId, int MachineNumber, string DisplayName, int SortOrder, bool IsActive,
    IReadOnlyList<LampInput>? Lamps, string? HeartbeatTopic);

/// <summary>
/// Machine set-up. Machines are deactivated, never deleted, so their history
/// stays reportable and auditable. Every save tells ingestion to reload its
/// topic map, so a new controller or a changed tower is picked up without a restart.
/// </summary>
public sealed class MachineAdminService(MonitoringDbContext db, NpgsqlDataSource dataSource, TimeProvider clock)
{
    public Task<List<Machine>> ListAsync(Guid plantId, CancellationToken ct = default) =>
        db.Machines.AsNoTracking().Where(m => m.PlantId == plantId)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.MachineNumber).ToListAsync(ct);

    public async Task<ServiceResult<Machine>> SaveAsync(MachineInput input, CancellationToken ct = default)
    {
        var errors = new ErrorBag();
        var name = input.DisplayName?.Trim() ?? "";
        if (input.MachineNumber <= 0) errors.Add("machineNumber", "Machine number must be a positive whole number.");
        if (name.Length is 0 or > 200) errors.Add("displayName", "Enter a name of up to 200 characters.");

        static string? Clean(string? t) => string.IsNullOrWhiteSpace(t) ? null : t.Trim();
        static bool BadTopic(string t) => t.Length > 256 || t.Contains('+') || t.Contains('#');

        var lamps = (input.Lamps ?? Array.Empty<LampInput>())
            .Select((l, i) => new MachineLamp
            {
                Position = i + 1,
                Color = l.Color?.Trim().ToLowerInvariant() ?? "",
                Signal = l.Signal?.Trim().ToLowerInvariant() ?? "",
                Topic = Clean(l.Topic) ?? "",
            }).ToList();

        if (lamps.Count is < MachineLamp.MinPerMachine or > MachineLamp.MaxPerMachine)
            errors.Add("lamps", $"A tower has {MachineLamp.MinPerMachine} or {MachineLamp.MaxPerMachine} lamps.");
        foreach (var (l, i) in lamps.Select((l, i) => (l, i)))
        {
            if (!LampColors.All.Contains(l.Color)) errors.Add($"lamps.{i}", "Choose the lamp's colour.");
            else if (!LampSignals.All.Contains(l.Signal)) errors.Add($"lamps.{i}", "Choose what the lamp means.");
            else if (l.Topic.Length == 0) errors.Add($"lamps.{i}", "Enter the topic this lamp is published on.");
            else if (BadTopic(l.Topic)) errors.Add($"lamps.{i}", "Not a valid topic (no wildcards, up to 256 characters).");
        }
        if (lamps.GroupBy(l => l.Signal).Any(g => g.Count() > 1)) errors.Add("lamps", "Each meaning can be given by one lamp only.");
        else if (!lamps.Any(l => l.Signal == LampSignals.Running) || !lamps.Any(l => l.Signal == LampSignals.Stopped))
            errors.Add("lamps", "One lamp must mean Running and one must mean Stopped.");

        var topics = lamps.Select(l => l.Topic).Where(t => t.Length > 0).ToList();
        if (topics.Count != topics.Distinct(StringComparer.Ordinal).Count()) errors.Add("lamps", "Each lamp needs its own topic.");

        var heartbeat = Clean(input.HeartbeatTopic);
        if (heartbeat is not null && BadTopic(heartbeat)) errors.Add("heartbeatTopic", "Not a valid topic (no wildcards, up to 256 characters).");

        if (await db.Machines.AnyAsync(m => m.PlantId == input.PlantId && m.MachineNumber == input.MachineNumber && m.Id != input.Id, ct))
            errors.Add("machineNumber", "Another machine in this plant has this number.");

        if (topics.Count > 0)
        {
            var clash = await db.Machines.AsNoTracking()
                .Where(m => m.Id != input.Id && m.IsActive && m.Lamps.Any(l => topics.Contains(l.Topic)))
                .Select(m => m.DisplayName).FirstOrDefaultAsync(ct);
            if (clash is not null) errors.Add("lamps", $"A lamp topic is already used by {clash}.");
        }

        if (errors.Any) return ServiceResult<Machine>.Invalid(errors.ToDictionary());

        var now = clock.GetUtcNow().UtcDateTime;
        Machine machine;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            if (input.Id is { } id)
            {
                var found = await db.Machines.IgnoreAutoIncludes().FirstOrDefaultAsync(m => m.Id == id && m.PlantId == input.PlantId, ct);
                if (found is null) return ServiceResult<Machine>.Missing();
                machine = found;
                // Replaced outright: a lamp moved up the tower or given another meaning keeps no stale key.
                await db.Set<MachineLamp>().Where(l => l.MachineId == id).ExecuteDeleteAsync(ct);
            }
            else
            {
                machine = new Machine { PlantId = input.PlantId, CreatedUtc = now };
                db.Machines.Add(machine);
            }

            machine.LineId = input.LineId;
            machine.MachineNumber = input.MachineNumber;
            machine.DisplayName = name;
            machine.SortOrder = input.SortOrder;
            machine.IsActive = input.IsActive;
            machine.HeartbeatTopic = heartbeat;
            machine.UpdatedUtc = now;
            foreach (var l in lamps) l.MachineId = machine.Id;
            db.Set<MachineLamp>().AddRange(lamps);

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        machine.Lamps = lamps;

        await PgNotify.SendAsync(dataSource, NotificationChannels.MonitoringConfig, NotificationChannels.MachinesChanged, ct);
        await PgNotify.SendAsync(dataSource, NotificationChannels.MonitoringConfig, NotificationChannels.LayoutsChanged(input.PlantId), ct);
        return ServiceResult<Machine>.Success(machine);
    }

    public async Task SetAssignmentsAsync(Guid userId, IReadOnlyCollection<Guid> machineIds, CancellationToken ct = default)
    {
        await db.MachineAssignments.Where(a => a.UserId == userId).ExecuteDeleteAsync(ct);
        db.MachineAssignments.AddRange(machineIds.Distinct().Select(m => new UserMachineAssignment { UserId = userId, MachineId = m }));
        await db.SaveChangesAsync(ct);
    }

    public Task<List<Guid>> AssignmentsAsync(Guid userId, CancellationToken ct = default) =>
        db.MachineAssignments.AsNoTracking().Where(a => a.UserId == userId).Select(a => a.MachineId).ToListAsync(ct);
}

/// <summary>Lamp set-ups the platform starts from.</summary>
public static class MachineLampDefaults
{
    /// <summary>
    /// A machine from the original Machine Monitor, which knew only red/yellow/green topics and a lamp count.
    /// A 2-lamp tower is red for stopped and amber for running, on the topic the old system called green;
    /// a 3-lamp tower is red, amber and green for stopped, warning and running. A missing green topic is
    /// "{prefix}/lamp3/status", the old system's own rule.
    /// </summary>
    public static List<MachineLamp> FromLegacy(int lightType, string? red, string? yellow, string? green)
    {
        if (string.IsNullOrWhiteSpace(green) && red is not null && Engine.TopicMap.TryParseDeviceTopic(red, out var prefix, out _, out _))
            green = $"{prefix}/lamp3/status";

        var lamps = new List<MachineLamp>();
        void Add(string color, string signal, string? topic)
        {
            if (!string.IsNullOrWhiteSpace(topic))
                lamps.Add(new MachineLamp { Position = lamps.Count + 1, Color = color, Signal = signal, Topic = topic.Trim() });
        }

        Add(LampColors.Red, LampSignals.Stopped, red);
        if (lightType == 2)
        {
            Add(LampColors.Amber, LampSignals.Running, green);
        }
        else
        {
            Add(LampColors.Amber, LampSignals.Warning, yellow);
            Add(LampColors.Green, LampSignals.Running, green);
        }
        return lamps;
    }
}
