using Microsoft.EntityFrameworkCore;
using Npgsql;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Live;

namespace PlantDigitalization.Modules.MachineMonitoring.Layouts;

public sealed record LayoutCellInput(int Row, int Column, Guid? MachineId, string? Label);

public sealed record LayoutInput(
    Guid? Id, Guid PlantId, string Name, int Rows, int Columns, int SortOrder, bool IsDefault, uint? Version,
    IReadOnlyList<LayoutCellInput> Cells);

/// <summary>
/// Admin-defined floor boards. Saving one notifies every open screen, so a
/// rearranged board appears on the operators' tablets without a reload.
/// </summary>
public sealed class LayoutService(MonitoringDbContext db, NpgsqlDataSource dataSource, TimeProvider clock)
{
    public const int MaxRows = 40;
    public const int MaxColumns = 40;

    public Task<List<FloorLayout>> ListAsync(Guid plantId, CancellationToken ct = default) =>
        db.Layouts.AsNoTracking().Include(l => l.Cells)
            .Where(l => l.PlantId == plantId)
            .OrderBy(l => l.SortOrder).ThenBy(l => l.Name)
            .ToListAsync(ct);

    public Task<FloorLayout?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.Layouts.AsNoTracking().Include(l => l.Cells).FirstOrDefaultAsync(l => l.Id == id, ct);

    public async Task<ServiceResult<FloorLayout>> SaveAsync(LayoutInput input, Guid userId, CancellationToken ct = default)
    {
        var errors = new ErrorBag();
        var name = input.Name?.Trim() ?? "";
        if (name.Length is 0 or > 100) errors.Add("name", "Enter a name of up to 100 characters.");
        if (input.Rows is < 1 or > MaxRows) errors.Add("rows", $"Rows must be between 1 and {MaxRows}.");
        if (input.Columns is < 1 or > MaxColumns) errors.Add("columns", $"Columns must be between 1 and {MaxColumns}.");

        var plantMachines = await db.Machines.AsNoTracking().Where(m => m.PlantId == input.PlantId).Select(m => m.Id).ToListAsync(ct);
        var allowed = plantMachines.ToHashSet();
        var positions = new HashSet<(int, int)>();
        var placed = new HashSet<Guid>();

        foreach (var c in input.Cells ?? Array.Empty<LayoutCellInput>())
        {
            if (c.Row < 0 || c.Row >= input.Rows || c.Column < 0 || c.Column >= input.Columns)
                errors.Add("cells", $"Cell ({c.Row + 1}, {c.Column + 1}) is outside the grid.");
            if (!positions.Add((c.Row, c.Column)))
                errors.Add("cells", $"Cell ({c.Row + 1}, {c.Column + 1}) is used twice.");
            if (c.MachineId is { } mid)
            {
                if (!allowed.Contains(mid)) errors.Add("cells", "A placed machine does not belong to this plant.");
                else if (!placed.Add(mid)) errors.Add("cells", "A machine can appear only once on a board.");
            }
            else if (string.IsNullOrWhiteSpace(c.Label))
            {
                errors.Add("cells", $"Cell ({c.Row + 1}, {c.Column + 1}) has neither a machine nor a label.");
            }
            if (c.Label is { Length: > 60 }) errors.Add("cells", "Labels can be up to 60 characters.");
        }

        if (await db.Layouts.AnyAsync(l => l.PlantId == input.PlantId && l.Name == name && l.Id != input.Id, ct))
            errors.Add("name", "Another board in this plant already has this name.");

        // A machine stands in one place on the floor, so it belongs to one board only.
        if (placed.Count > 0)
        {
            var elsewhere = await (
                from c in db.LayoutCells.AsNoTracking()
                join l in db.Layouts.AsNoTracking() on c.LayoutId equals l.Id
                join m in db.Machines.AsNoTracking() on c.MachineId equals m.Id
                where l.Id != input.Id && c.MachineId != null && placed.Contains(c.MachineId.Value)
                orderby m.SortOrder, m.MachineNumber
                select new { Machine = m.DisplayName, Board = l.Name }).ToListAsync(ct);
            foreach (var e in elsewhere)
                errors.Add("cells", $"{e.Machine} is already on the board \"{e.Board}\". Take it off that board first.");
        }

        if (errors.Any) return ServiceResult<FloorLayout>.Invalid(errors.ToDictionary());

        Guid layoutId;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            FloorLayout layout;
            if (input.Id is { } id)
            {
                var found = await db.Layouts.FirstOrDefaultAsync(l => l.Id == id && l.PlantId == input.PlantId, ct);
                if (found is null) return ServiceResult<FloorLayout>.Missing();
                layout = found;
                // The version the editor started from; the update fails if anyone saved since.
                if (input.Version is { } v) db.Entry(layout).Property(l => l.Version).OriginalValue = v;
                await db.LayoutCells.Where(c => c.LayoutId == id).ExecuteDeleteAsync(ct);
            }
            else
            {
                layout = new FloorLayout { PlantId = input.PlantId };
                db.Layouts.Add(layout);
            }

            layout.Name = name;
            layout.Rows = input.Rows;
            layout.Columns = input.Columns;
            layout.SortOrder = input.SortOrder;
            layout.IsDefault = input.IsDefault;
            layout.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
            layout.UpdatedBy = userId;

            if (input.IsDefault)
            {
                await db.Layouts.Where(l => l.PlantId == input.PlantId && l.Id != layout.Id && l.IsDefault)
                    .ExecuteUpdateAsync(s => s.SetProperty(l => l.IsDefault, false), ct);
            }

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                return ServiceResult<FloorLayout>.Stale();
            }

            db.LayoutCells.AddRange((input.Cells ?? Array.Empty<LayoutCellInput>()).Select(c => new FloorLayoutCell
            {
                LayoutId = layout.Id, Row = c.Row, Column = c.Column, MachineId = c.MachineId,
                Label = string.IsNullOrWhiteSpace(c.Label) ? null : c.Label.Trim(),
            }));
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Someone placed one of these machines on another board between the check above and this save.
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                return ServiceResult<FloorLayout>.Invalid("cells", "A machine on this board was just placed on another board. Reload and try again.");
            }
            await tx.CommitAsync(ct);
            layoutId = layout.Id;
        }
        db.ChangeTracker.Clear();

        await PgNotify.SendAsync(dataSource, NotificationChannels.MonitoringConfig, NotificationChannels.LayoutsChanged(input.PlantId), ct);
        return ServiceResult<FloorLayout>.Success((await GetAsync(layoutId, ct))!);
    }

    public async Task<bool> DeleteAsync(Guid plantId, Guid id, CancellationToken ct = default)
    {
        var deleted = await db.Layouts.Where(l => l.Id == id && l.PlantId == plantId).ExecuteDeleteAsync(ct);
        if (deleted > 0) await PgNotify.SendAsync(dataSource, NotificationChannels.MonitoringConfig, NotificationChannels.LayoutsChanged(plantId), ct);
        return deleted > 0;
    }

    /// <summary>A starting board for a plant that has none: every machine in sort order, ten to a row.</summary>
    public static LayoutInput DefaultFor(Guid plantId, IReadOnlyList<Machine> machines, int columns = 10)
    {
        var ordered = machines.Where(m => m.IsActive).OrderBy(m => m.SortOrder).ThenBy(m => m.MachineNumber).ToList();
        columns = Math.Clamp(Math.Min(columns, Math.Max(1, ordered.Count)), 1, MaxColumns);
        var rows = Math.Clamp((int)Math.Ceiling(ordered.Count / (double)columns), 1, MaxRows);
        var cells = ordered.Take(rows * columns).Select((m, i) => new LayoutCellInput(i / columns, i % columns, m.Id, null)).ToList();
        return new LayoutInput(null, plantId, "Production Floor", rows, columns, 0, true, null, cells);
    }
}
