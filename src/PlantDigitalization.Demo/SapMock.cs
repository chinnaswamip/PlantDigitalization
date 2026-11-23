using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using PlantDigitalization.Modules.Production.Sap;

namespace PlantDigitalization.Demo;

/// <summary>
/// A stand-in for SAP S/4HANA on the demo server, so the real connector can be shown end to end. It answers
/// the same OData V2 paths and payload shapes the connector uses for a customer system, enforces basic
/// authentication and the CSRF token, and keeps its own "SAP" data in the sap_mock schema.
/// </summary>
public sealed class SapMockStore(NpgsqlDataSource dataSource, TimeProvider clock)
{
    public sealed record MockOrder(string OrderNumber, string Material, string Description, string WorkCenter, int Quantity,
        double MachineMinutesPer100, DateTime PlannedStart, DateTime PlannedEnd, bool Released, bool TechnicallyComplete);

    public const string SchemaSql = """
        CREATE SCHEMA IF NOT EXISTS sap_mock;
        CREATE TABLE IF NOT EXISTS sap_mock.orders (
            order_number text PRIMARY KEY, material text NOT NULL, description text NOT NULL, work_center text NOT NULL,
            quantity int NOT NULL, unit text NOT NULL DEFAULT 'PC', machine_minutes_per_100 numeric NOT NULL,
            planned_start timestamptz NOT NULL, planned_end timestamptz NOT NULL, released boolean NOT NULL, technically_complete boolean NOT NULL,
            created_utc timestamptz NOT NULL DEFAULT now());
        CREATE TABLE IF NOT EXISTS sap_mock.confirmations (
            id bigserial PRIMARY KEY, confirmation_group text NOT NULL, confirmation_count int NOT NULL, order_number text NOT NULL,
            operation text NOT NULL, yield int NOT NULL, scrap int NOT NULL, unit text NOT NULL, start_utc timestamptz, end_utc timestamptz,
            machine_minutes numeric, final boolean NOT NULL, text text, created_utc timestamptz NOT NULL DEFAULT now());
        CREATE TABLE IF NOT EXISTS sap_mock.locks (order_number text PRIMARY KEY, until_utc timestamptz NOT NULL, by_user text NOT NULL);
        """;

    public static string GroupOf(string orderNumber) => "4" + orderNumber[^7..];

    public async Task EnsureSchemaAsync(CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand(SchemaSql);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task AddOrdersAsync(IEnumerable<MockOrder> orders, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        foreach (var o in orders)
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO sap_mock.orders (order_number, material, description, work_center, quantity, machine_minutes_per_100, planned_start, planned_end, released, technically_complete)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10) ON CONFLICT (order_number) DO NOTHING
                """, conn);
            foreach (var v in new object[] { o.OrderNumber, o.Material, o.Description, o.WorkCenter, o.Quantity, (decimal)Math.Round(o.MachineMinutesPer100, 3) })
                cmd.Parameters.Add(new NpgsqlParameter { Value = v });
            cmd.Parameters.Add(new NpgsqlParameter { Value = o.PlannedStart, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            cmd.Parameters.Add(new NpgsqlParameter { Value = o.PlannedEnd, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            cmd.Parameters.Add(new NpgsqlParameter { Value = o.Released });
            cmd.Parameters.Add(new NpgsqlParameter { Value = o.TechnicallyComplete });
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    public async Task<int> AddConfirmationAsync(string order, string operation, int yield, int scrap, string unit, DateTime? start, DateTime? end,
        double machineMinutes, bool final, string? text, DateTime createdUtc, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("""
            INSERT INTO sap_mock.confirmations (confirmation_group, confirmation_count, order_number, operation, yield, scrap, unit, start_utc, end_utc, machine_minutes, final, text, created_utc)
            VALUES ($1, (SELECT COALESCE(MAX(confirmation_count), 0) + 1 FROM sap_mock.confirmations WHERE order_number = $2), $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12)
            RETURNING confirmation_count
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = GroupOf(order) });
        cmd.Parameters.Add(new NpgsqlParameter { Value = order });
        cmd.Parameters.Add(new NpgsqlParameter { Value = operation });
        cmd.Parameters.Add(new NpgsqlParameter { Value = yield });
        cmd.Parameters.Add(new NpgsqlParameter { Value = scrap });
        cmd.Parameters.Add(new NpgsqlParameter { Value = unit });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)start ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)end ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (decimal)Math.Round(machineMinutes, 1) });
        cmd.Parameters.Add(new NpgsqlParameter { Value = final });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)text ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = createdUtc, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
    }

    public async Task LockAsync(string order, TimeSpan forTime, string byUser, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("INSERT INTO sap_mock.locks VALUES ($1, $2, $3) ON CONFLICT (order_number) DO UPDATE SET until_utc = EXCLUDED.until_utc");
        cmd.Parameters.Add(new NpgsqlParameter { Value = order });
        cmd.Parameters.Add(new NpgsqlParameter { Value = clock.GetUtcNow().UtcDateTime + forTime, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.Add(new NpgsqlParameter { Value = byUser });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Orders planned to start in the window. Like a planner running MRP, the stand-in keeps every work centre
    /// stocked with a couple of days of released orders.
    /// </summary>
    public async Task<List<MockOrder>> OrdersAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        await ReplenishAsync(ct);
        await using var cmd = dataSource.CreateCommand(
            "SELECT order_number, material, description, work_center, quantity, machine_minutes_per_100, planned_start, planned_end, released, technically_complete " +
            "FROM sap_mock.orders WHERE planned_start >= $1 AND planned_start <= $2 ORDER BY planned_start");
        cmd.Parameters.Add(new NpgsqlParameter { Value = from, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.Add(new NpgsqlParameter { Value = to, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        var list = new List<MockOrder>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new MockOrder(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), (double)r.GetDecimal(5),
                r.GetDateTime(6), r.GetDateTime(7), r.GetBoolean(8), r.GetBoolean(9)));
        return list;
    }

    private async Task ReplenishAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var last = new Dictionary<string, (DateTime End, string Material)>();
        await using (var cmd = dataSource.CreateCommand("SELECT DISTINCT ON (work_center) work_center, planned_end, material FROM sap_mock.orders ORDER BY work_center, planned_end DESC"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) last[r.GetString(0)] = (r.GetDateTime(1), r.GetString(2));

        var max = 0L;
        await using (var cmd = dataSource.CreateCommand("SELECT COALESCE(MAX(order_number::bigint), 100041200) FROM sap_mock.orders"))
            max = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);

        var add = new List<MockOrder>();
        var rnd = new Random((int)(now.Ticks / TimeSpan.TicksPerHour));
        foreach (var m in DemoPlant.Machines)
        {
            var (end, material) = last.TryGetValue(m.WorkCenter, out var l) ? l : (now, m.Materials[0]);
            while (end < now.AddDays(2))
            {
                var next = m.Materials[(Array.IndexOf(m.Materials, material) + 1) % m.Materials.Length];
                var qty = Math.Max(50, (int)Math.Round(rnd.Next(9, 20) * 3600 / m.CycleSeconds * 0.8 / 10) * 10);
                var start = (end > now ? end : now).AddMinutes(30);
                var finish = start.AddSeconds(qty * m.CycleSeconds / 0.85);
                add.Add(new MockOrder((++max).ToString(CultureInfo.InvariantCulture), next, DemoPlant.Materials[next], m.WorkCenter, qty, m.CycleSeconds * 100 / 60, start, finish, true, false));
                (end, material) = (finish, next);
            }
        }
        if (add.Count > 0) await AddOrdersAsync(add, ct);
    }

    /// <summary>Posts a confirmation. Null error means it was accepted.</summary>
    public async Task<(string? Error, int Status, string Group, int Count)> ConfirmAsync(JsonElement body, CancellationToken ct)
    {
        string S(string n) => body.TryGetProperty(n, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString() : "";
        int I(string n) => int.TryParse(S(n), NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : 0;
        var order = S("OrderID");

        await using (var cmd = dataSource.CreateCommand("SELECT technically_complete FROM sap_mock.orders WHERE order_number = $1"))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = order });
            if (await cmd.ExecuteScalarAsync(ct) is not bool) return ($"Order {order} does not exist", 404, "", 0);
        }
        await using (var cmd = dataSource.CreateCommand("SELECT by_user FROM sap_mock.locks WHERE order_number = $1 AND until_utc > $2"))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = order });
            cmd.Parameters.Add(new NpgsqlParameter { Value = clock.GetUtcNow().UtcDateTime, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            if (await cmd.ExecuteScalarAsync(ct) is string user) return ($"Order {order} is currently being processed by user {user}", 400, "", 0);
        }

        DateTime? Date(string n) => S(n) is { Length: > 0 } v ? SapClient.ODataDate(v) : null;
        var count = await AddConfirmationAsync(order, S("OrderOperation"), I("ConfirmationYieldQuantity"), I("ConfirmationScrapQuantity"), S("ConfirmationUnit"),
            Date("ConfirmedExecutionStartDate"), Date("ConfirmedExecutionEndDate"),
            double.TryParse(S("OpConfirmedWorkQuantity1"), NumberStyles.Float, CultureInfo.InvariantCulture, out var mm) ? mm : 0,
            S("FinalConfirmationType") == "X", S("ConfirmationText"), clock.GetUtcNow().UtcDateTime, ct);
        if (S("FinalConfirmationType") == "X")
        {
            await using var cmd = dataSource.CreateCommand("UPDATE sap_mock.orders SET technically_complete = true WHERE order_number = $1");
            cmd.Parameters.Add(new NpgsqlParameter { Value = order });
            await cmd.ExecuteNonQueryAsync(ct);
        }
        return (null, 201, GroupOf(order), count);
    }
}

public static class SapMockEndpoints
{
    public const string Root = "/sap-mock";
    private static readonly string CsrfToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null };

    private static bool Authorised(HttpContext http, SapOptions o)
    {
        var header = http.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)) return false;
        string decoded;
        try { decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..].Trim())); } catch (FormatException) { return false; }
        var expected = $"{o.User}:{o.Password}";
        return o.User.Length > 0 && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(decoded), Encoding.UTF8.GetBytes(expected));
    }

    private static IResult SapError(int status, string code, string message) =>
        Results.Json(new { error = new { code, message = new { lang = "en", value = message } } }, Json, statusCode: status);

    private static string ODate(DateTime utc) => $"/Date({new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds()})/";

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup(Root + "/sap/opu/odata/sap");

        g.MapGet("/API_PRODUCTION_ORDER_2_SRV/A_ProductionOrder_2", async (HttpContext http, SapMockStore store, IOptions<SapOptions> sap, TimeProvider clock) =>
        {
            if (!Authorised(http, sap.Value)) return Results.Unauthorized();
            var filter = http.Request.Query["$filter"].ToString();
            var dates = Regex.Matches(filter, @"datetime'([0-9T:\-]+)'").Select(m => DateTime.SpecifyKind(DateTime.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), DateTimeKind.Utc)).ToList();
            var now = clock.GetUtcNow().UtcDateTime;
            var orders = await store.OrdersAsync(dates.Count > 0 ? dates[0] : now.AddDays(-3), dates.Count > 1 ? dates[1] : now.AddDays(7), http.RequestAborted);
            var results = orders.Select(o => new Dictionary<string, object>
            {
                ["__metadata"] = new { type = "API_PRODUCTION_ORDER_2_SRV.A_ProductionOrder_2Type" },
                ["ManufacturingOrder"] = o.OrderNumber,
                ["ManufacturingOrderType"] = "PP01",
                ["Material"] = o.Material,
                ["MaterialDescription"] = o.Description,
                ["ProductionPlant"] = sap.Value.Plant,
                ["MfgOrderPlannedTotalQty"] = o.Quantity.ToString(CultureInfo.InvariantCulture),
                ["ProductionUnit"] = "PC",
                ["MfgOrderPlannedStartDate"] = ODate(o.PlannedStart),
                ["MfgOrderPlannedEndDate"] = ODate(o.PlannedEnd),
                ["OrderIsReleased"] = o.Released ? "X" : "",
                ["OrderIsTechnicallyCompleted"] = o.TechnicallyComplete ? "X" : "",
                ["to_ProductionOrderOperation"] = new
                {
                    results = new[]
                    {
                        new Dictionary<string, object>
                        {
                            ["ManufacturingOrderOperation"] = "0010",
                            ["WorkCenter"] = o.WorkCenter,
                            ["OperationReferenceQuantity"] = "100",
                            ["StandardWorkQuantity1"] = o.MachineMinutesPer100.ToString("0.###", CultureInfo.InvariantCulture),
                            ["StandardWorkQuantityUnit1"] = "MIN",
                            ["OpPlannedTotalQuantity"] = o.Quantity.ToString(CultureInfo.InvariantCulture),
                        },
                    },
                },
            });
            return Results.Json(new { d = new { results } }, Json);
        });

        g.MapGet("/API_PROD_ORDER_CONFIRMATION_2_SRV/", (HttpContext http, IOptions<SapOptions> sap) =>
        {
            if (!Authorised(http, sap.Value)) return Results.Unauthorized();
            if (http.Request.Headers["x-csrf-token"].ToString().Equals("Fetch", StringComparison.OrdinalIgnoreCase))
                http.Response.Headers["x-csrf-token"] = CsrfToken;
            return Results.Json(new { d = new { EntitySets = new[] { "ProdnOrdConf2" } } }, Json);
        });

        g.MapPost("/API_PROD_ORDER_CONFIRMATION_2_SRV/ProdnOrdConf2", async (HttpContext http, SapMockStore store, IOptions<SapOptions> sap) =>
        {
            if (!Authorised(http, sap.Value)) return Results.Unauthorized();
            if (http.Request.Headers["x-csrf-token"].ToString() != CsrfToken)
            {
                http.Response.Headers["x-csrf-token"] = "Required";
                return SapError(403, "/IWFND/MED/170", "CSRF token validation failed");
            }
            using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: http.RequestAborted);
            var (error, status, group, count) = await store.ConfirmAsync(doc.RootElement, http.RequestAborted);
            if (error is not null) return SapError(status, "RU/505", error);
            var b = doc.RootElement;
            return Results.Json(new
            {
                d = new
                {
                    ConfirmationGroup = group,
                    ConfirmationCount = count.ToString(CultureInfo.InvariantCulture),
                    OrderID = b.GetProperty("OrderID").GetString(),
                    ConfirmationYieldQuantity = b.GetProperty("ConfirmationYieldQuantity").GetString(),
                    ConfirmationScrapQuantity = b.GetProperty("ConfirmationScrapQuantity").GetString(),
                },
            }, Json, statusCode: 201);
        });
    }
}
