using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace PlantDigitalization.Modules.Production.Sap;

/// <summary>Connection to SAP S/4HANA. Credentials come from secrets, never appsettings.json.</summary>
public sealed class SapOptions
{
    public const string SectionName = "Sap";

    public bool Enabled { get; set; }
    /// <summary>The S/4HANA API host, for example https://my000000-api.s4hana.cloud.sap. OData paths are appended.</summary>
    public string BaseUrl { get; set; } = "";
    /// <summary>Communication user of the communication arrangement.</summary>
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public string Client { get; set; } = "";
    public string Plant { get; set; } = "";
    /// <summary>The platform plant (by code) that the SAP plant's orders belong to.</summary>
    public string LinkedPlantCode { get; set; } = "";
    /// <summary>A display name for the connected system, for example "S/4HANA Cloud (PRD)".</summary>
    public string SystemName { get; set; } = "SAP S/4HANA";
    /// <summary>Shown instead of the host on the integration page, for example on a demo server.</summary>
    public string? DisplayHost { get; set; }
    public int OrderSyncMinutes { get; set; } = 15;
    public int ConfirmationMinutes { get; set; } = 10;
    /// <summary>How far ahead released orders are pulled.</summary>
    public int LookAheadDays { get; set; } = 7;
}

public sealed record SapOrder(string OrderNumber, string Operation, string Material, string MaterialDescription, string WorkCenter,
    int PlannedQuantity, string Unit, double StandardCycleSeconds, DateTime PlannedStartUtc, DateTime PlannedEndUtc, bool Released, bool TechnicallyComplete);

public sealed record SapConfirmationRequest(string OrderNumber, string Operation, int Yield, int Scrap, string Unit, DateTime FromUtc, DateTime ToUtc,
    double MachineMinutes, bool Final, string Text);

public sealed record SapPostResult(bool Ok, string? Reference, string Message);

/// <summary>
/// Talks to S/4HANA through its released OData APIs, the only integration a public cloud edition allows:
/// production orders with their operations are read, and confirmations (yield, scrap, machine time) are
/// posted back. Writes fetch a CSRF token first, as SAP Gateway requires.
/// </summary>
public sealed class SapClient(HttpClient http, IOptions<SapOptions> options)
{
    public const string OrderService = "/sap/opu/odata/sap/API_PRODUCTION_ORDER_2_SRV";
    public const string ConfirmationService = "/sap/opu/odata/sap/API_PROD_ORDER_CONFIRMATION_2_SRV";

    private SapOptions O => options.Value;

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var url = O.BaseUrl.TrimEnd('/') + path + (string.IsNullOrEmpty(O.Client) ? "" : (path.Contains('?') ? "&" : "?") + "sap-client=" + O.Client);
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{O.User}:{O.Password}")));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return req;
    }

    public async Task<List<SapOrder>> GetOrdersAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var filter = Uri.EscapeDataString(
            $"ProductionPlant eq '{O.Plant}' and MfgOrderPlannedStartDate ge datetime'{fromUtc:yyyy-MM-ddTHH:mm:ss}' and MfgOrderPlannedStartDate le datetime'{toUtc:yyyy-MM-ddTHH:mm:ss}'");
        using var req = Request(HttpMethod.Get, $"{OrderService}/A_ProductionOrder_2?$filter={filter}&$expand=to_ProductionOrderOperation&$format=json");
        using var res = await http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStreamAsync(ct));

        var list = new List<SapOrder>();
        foreach (var o in doc.RootElement.GetProperty("d").GetProperty("results").EnumerateArray())
        {
            var ops = o.TryGetProperty("to_ProductionOrderOperation", out var t) && t.TryGetProperty("results", out var r) ? r.EnumerateArray().ToList() : [];
            var op = ops.FirstOrDefault();
            var baseQty = Num(op, "OperationReferenceQuantity", 1);
            // Machine time is a standard value per base quantity, in minutes here.
            var machineMinutes = Num(op, "StandardWorkQuantity1", 0);
            list.Add(new SapOrder(
                Str(o, "ManufacturingOrder"), op.ValueKind == JsonValueKind.Object ? Str(op, "ManufacturingOrderOperation") : "0010",
                Str(o, "Material"), Str(o, "MaterialDescription"),
                op.ValueKind == JsonValueKind.Object ? Str(op, "WorkCenter") : Str(o, "WorkCenter"),
                (int)Math.Round(Num(o, "MfgOrderPlannedTotalQty", 0)), Str(o, "ProductionUnit"),
                baseQty > 0 ? Math.Round(machineMinutes * 60 / baseQty, 1) : 0,
                ODataDate(Str(o, "MfgOrderPlannedStartDate")), ODataDate(Str(o, "MfgOrderPlannedEndDate")),
                Str(o, "OrderIsReleased") == "X", Str(o, "OrderIsTechnicallyCompleted") == "X"));
        }
        return list;
    }

    public async Task<SapPostResult> PostConfirmationAsync(SapConfirmationRequest c, CancellationToken ct)
    {
        // SAP Gateway: fetch a CSRF token (and its session cookie) before any write.
        string? token;
        using (var fetch = Request(HttpMethod.Get, ConfirmationService + "/"))
        {
            fetch.Headers.Add("x-csrf-token", "Fetch");
            using var res = await http.SendAsync(fetch, ct);
            if (!res.IsSuccessStatusCode) return new(false, null, $"CSRF token request failed: {(int)res.StatusCode} {res.ReasonPhrase}");
            token = res.Headers.TryGetValues("x-csrf-token", out var v) ? v.FirstOrDefault() : null;
        }

        using var req = Request(HttpMethod.Post, ConfirmationService + "/ProdnOrdConf2");
        if (token is not null) req.Headers.Add("x-csrf-token", token);
        req.Content = JsonContent.Create(new Dictionary<string, object?>
        {
            ["OrderID"] = c.OrderNumber,
            ["OrderOperation"] = c.Operation,
            ["ConfirmationYieldQuantity"] = c.Yield.ToString(CultureInfo.InvariantCulture),
            ["ConfirmationScrapQuantity"] = c.Scrap.ToString(CultureInfo.InvariantCulture),
            ["ConfirmationUnit"] = c.Unit,
            ["PostingDate"] = $"/Date({new DateTimeOffset(c.ToUtc.Date, TimeSpan.Zero).ToUnixTimeMilliseconds()})/",
            ["ConfirmedExecutionStartDate"] = $"/Date({new DateTimeOffset(c.FromUtc).ToUnixTimeMilliseconds()})/",
            ["ConfirmedExecutionEndDate"] = $"/Date({new DateTimeOffset(c.ToUtc).ToUnixTimeMilliseconds()})/",
            ["OpConfirmedWorkQuantity1"] = Math.Round(c.MachineMinutes, 1).ToString(CultureInfo.InvariantCulture),
            ["OpWorkQuantityUnit1"] = "MIN",
            ["FinalConfirmationType"] = c.Final ? "X" : "",
            ["ConfirmationText"] = c.Text.Length > 40 ? c.Text[..40] : c.Text,
        });

        using var post = await http.SendAsync(req, ct);
        var body = await post.Content.ReadAsStringAsync(ct);
        if (!post.IsSuccessStatusCode)
        {
            var message = Regex.Match(body, "\"value\"\\s*:\\s*\"([^\"]+)\"") is { Success: true } m ? m.Groups[1].Value : body;
            return new(false, null, $"{(int)post.StatusCode}: {(message.Length > 300 ? message[..300] : message)}");
        }
        using var doc = JsonDocument.Parse(body);
        var d = doc.RootElement.GetProperty("d");
        return new(true, $"{Str(d, "ConfirmationGroup")}/{Str(d, "ConfirmationCount")}", "Posted");
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString() : "";

    private static double Num(JsonElement e, string name, double fallback) =>
        double.TryParse(Str(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    /// <summary>OData V2 dates: "/Date(1700000000000)/".</summary>
    public static DateTime ODataDate(string value)
    {
        var m = Regex.Match(value, @"/Date\((-?\d+)");
        return m.Success ? DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).UtcDateTime : default;
    }
}
