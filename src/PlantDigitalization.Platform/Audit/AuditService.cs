using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Platform.Data;

namespace PlantDigitalization.Platform.Audit;

public sealed record AuditContext(Guid? UserId, string UserName, string? IpAddress, string? UserAgent = null, string? CorrelationId = null);

/// <summary>
/// Writes the tamper-evident audit trail. Rows are chained with SHA-256, and a
/// PostgreSQL advisory lock serialises writers so the chain stays linear even
/// when several app instances write at once.
/// </summary>
public sealed class AuditService(PlatformDbContext db, TimeProvider clock)
{
    // Arbitrary but fixed: every writer of the audit chain takes this lock.
    private const long ChainLockKey = 0x5444_4155_4449_5401;

    public async Task WriteAsync(
        AuditContext who, string action, string entityType, string entityId,
        Guid? plantId = null, object? details = null, CancellationToken ct = default, string? moduleKey = null)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", new object[] { ChainLockKey }, ct);

            var previous = await db.AuditEntries.AsNoTracking()
                .OrderByDescending(a => a.Id)
                .Select(a => a.Hash)
                .FirstOrDefaultAsync(ct) ?? "";

            var entry = new AuditEntry
            {
                TimestampUtc = ToMicroseconds(clock.GetUtcNow().UtcDateTime),
                UserId = who.UserId,
                UserName = who.UserName,
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                PlantId = plantId,
                Details = details is null ? null : JsonSerializer.Serialize(details),
                IpAddress = who.IpAddress,
                ModuleKey = moduleKey,
                UserAgent = Truncate(who.UserAgent, 512),
                CorrelationId = Truncate(who.CorrelationId, 64),
                PreviousHash = previous,
            };
            entry.Hash = ComputeHash(entry);

            db.AuditEntries.Add(entry);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
        });
    }

    // PostgreSQL keeps microseconds; .NET keeps 100 ns ticks. Hash what will actually be stored.
    private static DateTime ToMicroseconds(DateTime utc) =>
        new(utc.Ticks - utc.Ticks % 10, DateTimeKind.Utc);

    private static string? Truncate(string? v, int max) => v is null ? null : v.Length <= max ? v : v[..max];

    public static string ComputeHash(AuditEntry e)
    {
        var canonical = string.Join('\u001f',
            e.PreviousHash,
            e.TimestampUtc.ToString("O"),
            e.UserId?.ToString("N") ?? "",
            e.UserName,
            e.Action,
            e.EntityType,
            e.EntityId,
            e.PlantId?.ToString("N") ?? "",
            e.Details ?? "",
            e.IpAddress ?? "");

        // Rows written before the portal have none of these; their hash stays exactly as it was.
        if (e.ModuleKey is not null || e.UserAgent is not null || e.CorrelationId is not null)
            canonical = string.Join('\u001f', canonical, e.ModuleKey ?? "", e.UserAgent ?? "", e.CorrelationId ?? "");

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    /// <summary>Walks the whole chain and returns the first broken row, or null when intact.</summary>
    public async Task<long?> VerifyChainAsync(CancellationToken ct = default)
    {
        var previous = "";
        await foreach (var entry in db.AuditEntries.AsNoTracking().OrderBy(a => a.Id).AsAsyncEnumerable().WithCancellation(ct))
        {
            if (entry.PreviousHash != previous || ComputeHash(entry) != entry.Hash) return entry.Id;
            previous = entry.Hash;
        }
        return null;
    }
}
