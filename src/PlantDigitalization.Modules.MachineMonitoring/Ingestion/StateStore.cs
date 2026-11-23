using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.MachineMonitoring.Live;

namespace PlantDigitalization.Modules.MachineMonitoring.Ingestion;

/// <summary>
/// Persists engine output. Each change is one transaction: the state upsert,
/// any history rows, and the live notification, which PostgreSQL only delivers
/// on commit, so a screen never hears about a change that was not saved.
/// Plain SQL here because this is the hot path; the schema is owned by EF migrations.
/// </summary>
public sealed class StateStore(NpgsqlDataSource dataSource)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string UpsertSql = """
        INSERT INTO monitoring.machine_current_state (
            machine_id,
            red_is_on, red_is_blinking, red_is_offline_cached, red_last_toggle_utc, red_last_message_utc, red_recent_toggle_count,
            yellow_is_on, yellow_is_blinking, yellow_is_offline_cached, yellow_last_toggle_utc, yellow_last_message_utc, yellow_recent_toggle_count,
            green_is_on, green_is_blinking, green_is_offline_cached, green_last_toggle_utc, green_last_message_utc, green_recent_toggle_count,
            last_heartbeat_utc, uptime_seconds, wifi_rssi, firmware, ip_address, is_offline, status, status_since_utc, updated_utc)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19, $20, $21, $22, $23, $24, $25, $26, $27, $28)
        ON CONFLICT (machine_id) DO UPDATE SET
            red_is_on = EXCLUDED.red_is_on, red_is_blinking = EXCLUDED.red_is_blinking, red_is_offline_cached = EXCLUDED.red_is_offline_cached,
            red_last_toggle_utc = EXCLUDED.red_last_toggle_utc, red_last_message_utc = EXCLUDED.red_last_message_utc, red_recent_toggle_count = EXCLUDED.red_recent_toggle_count,
            yellow_is_on = EXCLUDED.yellow_is_on, yellow_is_blinking = EXCLUDED.yellow_is_blinking, yellow_is_offline_cached = EXCLUDED.yellow_is_offline_cached,
            yellow_last_toggle_utc = EXCLUDED.yellow_last_toggle_utc, yellow_last_message_utc = EXCLUDED.yellow_last_message_utc, yellow_recent_toggle_count = EXCLUDED.yellow_recent_toggle_count,
            green_is_on = EXCLUDED.green_is_on, green_is_blinking = EXCLUDED.green_is_blinking, green_is_offline_cached = EXCLUDED.green_is_offline_cached,
            green_last_toggle_utc = EXCLUDED.green_last_toggle_utc, green_last_message_utc = EXCLUDED.green_last_message_utc, green_recent_toggle_count = EXCLUDED.green_recent_toggle_count,
            last_heartbeat_utc = EXCLUDED.last_heartbeat_utc, uptime_seconds = EXCLUDED.uptime_seconds, wifi_rssi = EXCLUDED.wifi_rssi,
            firmware = EXCLUDED.firmware, ip_address = EXCLUDED.ip_address, is_offline = EXCLUDED.is_offline,
            status = EXCLUDED.status, status_since_utc = EXCLUDED.status_since_utc, updated_utc = EXCLUDED.updated_utc
        """;

    public async Task SaveAsync(StateChange change, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var s = change.Snapshot;

        await using (var cmd = new NpgsqlCommand(UpsertSql, conn, tx))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = s.MachineId });
            foreach (var lamp in new[] { s.Red, s.Yellow, s.Green })
            {
                cmd.Parameters.Add(new NpgsqlParameter { Value = lamp.IsOn });
                cmd.Parameters.Add(new NpgsqlParameter { Value = lamp.IsBlinking });
                cmd.Parameters.Add(new NpgsqlParameter { Value = lamp.IsOfflineCached });
                cmd.Parameters.Add(Timestamp(lamp.LastToggleUtc));
                cmd.Parameters.Add(Timestamp(lamp.LastMessageUtc));
                cmd.Parameters.Add(new NpgsqlParameter { Value = lamp.RecentToggleCount });
            }
            cmd.Parameters.Add(Timestamp(s.LastHeartbeatUtc));
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)s.UptimeSeconds ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)s.WifiRssi ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)s.Firmware ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Varchar });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)s.IpAddress ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Varchar });
            cmd.Parameters.Add(new NpgsqlParameter { Value = s.IsOffline });
            cmd.Parameters.Add(new NpgsqlParameter { Value = s.Status });
            cmd.Parameters.Add(Timestamp(s.StatusSinceUtc));
            cmd.Parameters.Add(Timestamp(s.UpdatedUtc));
            await cmd.ExecuteNonQueryAsync(ct);
        }

        foreach (var e in change.LampEvents)
        {
            await using var cmd = new NpgsqlCommand(
                "INSERT INTO monitoring.machine_status_events (machine_id, light_color, is_on, timestamp_utc) VALUES ($1, $2, $3, $4)", conn, tx);
            cmd.Parameters.Add(new NpgsqlParameter { Value = e.MachineId });
            cmd.Parameters.Add(new NpgsqlParameter { Value = e.LightColor });
            cmd.Parameters.Add(new NpgsqlParameter { Value = e.IsOn });
            cmd.Parameters.Add(Timestamp(e.TimestampUtc));
            await cmd.ExecuteNonQueryAsync(ct);
        }

        if (change.Heartbeat is { } h)
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO monitoring.machine_heartbeats (machine_id, timestamp_utc, uptime_seconds, wifi_rssi, firmware, ip_address,
                    red_on, yellow_on, green_on, red_blinking, yellow_blinking, green_blinking)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12)
                """, conn, tx);
            cmd.Parameters.Add(new NpgsqlParameter { Value = h.MachineId });
            cmd.Parameters.Add(Timestamp(h.TimestampUtc));
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)h.UptimeSeconds ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)h.WifiRssi ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)h.Firmware ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Varchar });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)h.IpAddress ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Varchar });
            foreach (var b in new[] { h.RedOn, h.YellowOn, h.GreenOn, h.RedBlinking, h.YellowBlinking, h.GreenBlinking })
                cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)b ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
            await cmd.ExecuteNonQueryAsync(ct);
        }

        if (change.Connectivity is { } c)
        {
            await using var cmd = new NpgsqlCommand(
                "INSERT INTO monitoring.machine_connectivity_events (machine_id, is_online, timestamp_utc, last_seen_utc) VALUES ($1, $2, $3, $4)", conn, tx);
            cmd.Parameters.Add(new NpgsqlParameter { Value = c.MachineId });
            cmd.Parameters.Add(new NpgsqlParameter { Value = c.IsOnline });
            cmd.Parameters.Add(Timestamp(c.TimestampUtc));
            cmd.Parameters.Add(Timestamp(c.LastSeenUtc));
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await using (var cmd = new NpgsqlCommand("SELECT pg_notify($1, $2)", conn, tx))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = NotificationChannels.MachineState });
            cmd.Parameters.Add(new NpgsqlParameter { Value = JsonSerializer.Serialize(MachineStateMessage.From(s), Json) });
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    public async Task<int> DeleteHeartbeatsOlderThanAsync(DateTime cutoffUtc, int batchSize, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("""
            DELETE FROM monitoring.machine_heartbeats
            WHERE id IN (SELECT id FROM monitoring.machine_heartbeats WHERE timestamp_utc < $1 LIMIT $2)
            """);
        cmd.Parameters.Add(Timestamp(cutoffUtc));
        cmd.Parameters.Add(new NpgsqlParameter { Value = batchSize });
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private static NpgsqlParameter Timestamp(DateTime? utc) =>
        new() { Value = utc is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz };

    public static JsonSerializerOptions JsonOptions => Json;
}
