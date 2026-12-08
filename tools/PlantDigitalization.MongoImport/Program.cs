using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Driver;
using Npgsql;
using NpgsqlTypes;
using PlantDigitalization.Modules.MachineMonitoring.Data;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.MachineMonitoring.Layouts;
using PlantDigitalization.Modules.MachineMonitoring.Machines;
using PlantDigitalization.Platform;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Organisation;

// One-off import of an original Machine Monitor installation (MongoDB) into
// Plant Digitalization (PostgreSQL). Safe to re-run: machines and users are
// matched and updated, and history is only copied for machines that have none.
//
//   dotnet run --project tools/PlantDigitalization.MongoImport -- \
//     --mongo mongodb://127.0.0.1:27017 --mongo-db MachineMonitorProd \
//     --plant-code YKK-BAWAL --plant-name "YKK India - Bawal" --time-zone Asia/Kolkata \
//     [--super-admin demo@traciumtech.com] [--heartbeat-days 90] [--dry-run]

var opts = ParseArgs(args);
string Arg(string key, string? fallback = null) =>
    opts.TryGetValue(key, out var v) ? v : fallback ?? throw new ArgumentException($"Missing --{key}");

var config = new ConfigurationBuilder()
    .AddUserSecrets(typeof(Program).Assembly, optional: true)
    .AddEnvironmentVariables()
    .Build();

var dryRun = opts.ContainsKey("dry-run");
var mongo = new MongoClient(Arg("mongo")).GetDatabase(Arg("mongo-db"));
var plantCode = Arg("plant-code");
var heartbeatDays = int.Parse(Arg("heartbeat-days", "90"));

await using var dataSource = new NpgsqlDataSourceBuilder(config.GetRequiredConnectionString()).Build();
await using var platform = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
    .Also(o => o.UsePlantDatabase(dataSource, PlatformDbContext.Schema)).Options);
await using var monitoring = new MonitoringDbContext(new DbContextOptionsBuilder<MonitoringDbContext>()
    .Also(o => o.UsePlantDatabase(dataSource, MonitoringDbContext.Schema)).Options);

var now = DateTime.UtcNow;
Console.WriteLine($"Import from MongoDB '{Arg("mongo-db")}' into plant {plantCode}{(dryRun ? " (dry run: nothing is written)" : "")}");

// ---------------------------------------------------------------- plant
var plant = await platform.Plants.FirstOrDefaultAsync(p => p.Code == plantCode);
if (plant is null)
{
    plant = new Plant { Code = plantCode, Name = Arg("plant-name", plantCode), TimeZone = Arg("time-zone", "Asia/Kolkata"), CreatedUtc = now };
    platform.Plants.Add(plant);
    Console.WriteLine($"  plant: created {plant.Code} '{plant.Name}' ({plant.TimeZone})");
}
else Console.WriteLine($"  plant: using existing {plant.Code} '{plant.Name}'");
if (!dryRun) await platform.SaveChangesAsync();

// ------------------------------------------------------------- machines
var byNumber = new Dictionary<int, Machine>();
foreach (var doc in await mongo.GetCollection<BsonDocument>("Machines").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync())
{
    var number = Int(doc, "MachineNumber");
    if (number <= 0) { Console.WriteLine("  machine: skipped a record with no machine number"); continue; }

    var topics = doc.GetValue("Topics", new BsonDocument()).AsBsonDocument;
    string? Topic(Func<string, bool> match) => topics.Elements.FirstOrDefault(e => match(e.Name.Trim())).Value is { IsString: true } v ? v.AsString : null;

    var m = await monitoring.Machines.FirstOrDefaultAsync(x => x.PlantId == plant.Id && x.MachineNumber == number);
    var isNew = m is null;
    m ??= new Machine { PlantId = plant.Id, MachineNumber = number, CreatedUtc = now };
    m.DisplayName = Str(doc, "DisplayName") ?? $"M/C-{number:00}";
    m.SortOrder = Int(doc, "FloorPosition");
    m.IsActive = Bool(doc, "IsActive") ?? true;
    // A tower already set up here wins over the old system's red/yellow/green topics.
    if (m.Lamps.Count == 0)
    {
        var lightType = Int(doc, "LightType") is var lt && lt is 2 or 3 ? lt : 3;
        m.Lamps = MachineLampDefaults.FromLegacy(lightType,
            Topic(k => k.Equals("red", StringComparison.OrdinalIgnoreCase)),
            Topic(k => k.Equals("yellow", StringComparison.OrdinalIgnoreCase)),
            Topic(k => k.Equals("green", StringComparison.OrdinalIgnoreCase)));
    }
    // The original database spells it "Hearbeat"; match the part both spellings share.
    m.HeartbeatTopic = Topic(k => k.Contains("beat", StringComparison.OrdinalIgnoreCase));
    m.UpdatedUtc = now;
    if (isNew) monitoring.Machines.Add(m);
    byNumber[number] = m;
    var tower = string.Join(", ", m.Lamps.OrderBy(l => l.Position).Select(l => $"{l.Color}={l.Signal} {l.Topic}"));
    Console.WriteLine($"  machine {number}: {(isNew ? "created" : "updated")} '{m.DisplayName}'  lamps: {tower}  heartbeat={m.HeartbeatTopic}");
}

var map = TopicMap.Build(byNumber.Values);
foreach (var w in map.Warnings) Console.WriteLine($"  note: {w}");
if (!dryRun) await monitoring.SaveChangesAsync();

// ---------------------------------------------------------------- state
foreach (var doc in await mongo.GetCollection<BsonDocument>("MachineCurrentState").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync())
{
    if (!byNumber.TryGetValue(Int(doc, "_id"), out var m)) continue;
    if (await monitoring.States.AnyAsync(s => s.MachineId == m.Id)) continue;

    LampState Lamp(string name)
    {
        var l = doc.GetValue(name, new BsonDocument()).AsBsonDocument;
        return new LampState
        {
            IsOn = Bool(l, "IsOn") ?? false, IsBlinking = Bool(l, "IsBlinking") ?? false, IsOfflineCached = Bool(l, "IsOfflineCached") ?? false,
            LastToggleUtc = Date(l, "LastToggleUtc"), LastMessageUtc = Date(l, "LastMessageUtc"), RecentToggleCount = Int(l, "RecentToggleCount"),
        };
    }

    var state = new MachineState
    {
        MachineId = m.Id, Red = Lamp("Red"), Yellow = Lamp("Yellow"), Green = Lamp("Green"),
        LastHeartbeatUtc = Date(doc, "LastHeartbeatUtc"), UptimeSeconds = Long(doc, "UptimeSeconds"), WifiRssi = NullableInt(doc, "WifiRssi"),
        Firmware = Str(doc, "Firmware"), IpAddress = Str(doc, "IpAddress"), UpdatedUtc = now,
    };
    // Re-evaluate offline against the clock rather than trusting the old flag.
    state.IsOffline = StateEngine.IsQuiet(state, now, TimeSpan.FromSeconds(180));
    state.Status = StateEngine.StatusOf(state.IsOffline, state.Red.IsOn, state.Yellow.IsOn, state.Green.IsOn);
    state.StatusSinceUtc = state.IsOffline ? state.LastSeenUtc : new[] { state.Red, state.Yellow, state.Green }.Max(l => l.LastToggleUtc) ?? state.LastSeenUtc;
    monitoring.States.Add(state);
    Console.WriteLine($"  state {m.MachineNumber}: {state.Status} (last seen {state.LastSeenUtc:u})");
}
if (!dryRun) await monitoring.SaveChangesAsync();

// -------------------------------------------------------------- history
var heartbeatCutoff = now.AddDays(-heartbeatDays);
foreach (var (number, m) in byNumber)
{
    if (await monitoring.StatusEvents.AnyAsync(e => e.MachineId == m.Id) || await monitoring.ConnectivityEvents.AnyAsync(e => e.MachineId == m.Id))
    {
        Console.WriteLine($"  history {number}: already present, skipped");
        continue;
    }

    var filter = Builders<BsonDocument>.Filter.Eq("MachineNumber", number) | Builders<BsonDocument>.Filter.Eq("MachineNumber", (double)number);
    var status = await mongo.GetCollection<BsonDocument>("MachineStatusHistory").Find(filter).ToListAsync();
    var conn = await mongo.GetCollection<BsonDocument>("MachineConnectivityHistory").Find(filter).ToListAsync();
    var beats = await mongo.GetCollection<BsonDocument>("MachineHeartbeats")
        .Find(filter & Builders<BsonDocument>.Filter.Gte("TimestampUtc", heartbeatCutoff)).ToListAsync();

    Console.WriteLine($"  history {number}: {status.Count} lamp changes, {conn.Count} connectivity changes, {beats.Count} heartbeats");
    if (dryRun) continue;

    await using var c = await dataSource.OpenConnectionAsync();
    await using (var w = await c.BeginBinaryImportAsync("COPY monitoring.machine_status_events (machine_id, light_color, is_on, timestamp_utc) FROM STDIN (FORMAT BINARY)"))
    {
        foreach (var d in status.Where(d => Date(d, "TimestampUtc") is not null).OrderBy(d => Date(d, "TimestampUtc")))
        {
            await w.StartRowAsync();
            await w.WriteAsync(m.Id, NpgsqlDbType.Uuid);
            await w.WriteAsync((Str(d, "LightColor") ?? "").ToLowerInvariant(), NpgsqlDbType.Varchar);
            await w.WriteAsync(Bool(d, "IsOn") ?? false, NpgsqlDbType.Boolean);
            await w.WriteAsync(Date(d, "TimestampUtc")!.Value, NpgsqlDbType.TimestampTz);
        }
        await w.CompleteAsync();
    }
    await using (var w = await c.BeginBinaryImportAsync("COPY monitoring.machine_connectivity_events (machine_id, is_online, timestamp_utc, last_seen_utc) FROM STDIN (FORMAT BINARY)"))
    {
        foreach (var d in conn.Where(d => Date(d, "TimestampUtc") is not null).OrderBy(d => Date(d, "TimestampUtc")))
        {
            var ts = Date(d, "TimestampUtc")!.Value;
            await w.StartRowAsync();
            await w.WriteAsync(m.Id, NpgsqlDbType.Uuid);
            await w.WriteAsync(Bool(d, "IsOnline") ?? false, NpgsqlDbType.Boolean);
            await w.WriteAsync(ts, NpgsqlDbType.TimestampTz);
            await w.WriteAsync(Date(d, "LastSeenUtc") ?? ts, NpgsqlDbType.TimestampTz);
        }
        await w.CompleteAsync();
    }
    await using (var w = await c.BeginBinaryImportAsync("COPY monitoring.machine_heartbeats (machine_id, timestamp_utc, uptime_seconds, wifi_rssi, firmware, ip_address, red_on, yellow_on, green_on, red_blinking, yellow_blinking, green_blinking) FROM STDIN (FORMAT BINARY)"))
    {
        foreach (var d in beats.Where(d => Date(d, "TimestampUtc") is not null).OrderBy(d => Date(d, "TimestampUtc")))
        {
            await w.StartRowAsync();
            await w.WriteAsync(m.Id, NpgsqlDbType.Uuid);
            await w.WriteAsync(Date(d, "TimestampUtc")!.Value, NpgsqlDbType.TimestampTz);
            await WriteNullable(w, Long(d, "UptimeSeconds"), NpgsqlDbType.Bigint);
            await WriteNullable(w, NullableInt(d, "WifiRssi"), NpgsqlDbType.Integer);
            await WriteNullable(w, Str(d, "Firmware"), NpgsqlDbType.Varchar);
            await WriteNullable(w, Str(d, "IpAddress"), NpgsqlDbType.Varchar);
            foreach (var k in new[] { "RedOn", "YellowOn", "GreenOn", "RedBlinking", "YellowBlinking", "GreenBlinking" })
                await WriteNullable(w, Bool(d, k), NpgsqlDbType.Boolean);
        }
        await w.CompleteAsync();
    }
}

// ---------------------------------------------------------------- users
var usersByEmail = new Dictionary<string, AppUser>(StringComparer.OrdinalIgnoreCase);
foreach (var doc in await mongo.GetCollection<BsonDocument>("Users").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync())
{
    var userName = Str(doc, "UserName");
    if (string.IsNullOrWhiteSpace(userName)) continue;
    var normalized = userName.ToUpperInvariant();

    var u = await platform.Users.FirstOrDefaultAsync(x => x.NormalizedUserName == normalized);
    if (u is null)
    {
        // The password hash is ASP.NET Core Identity's own format, so people keep their existing password.
        u = new AppUser
        {
            UserName = userName, NormalizedUserName = normalized,
            Email = Str(doc, "Email"), NormalizedEmail = Str(doc, "NormalizedEmail") ?? Str(doc, "Email")?.ToUpperInvariant(),
            EmailConfirmed = Bool(doc, "EmailConfirmed") ?? true,
            PasswordHash = Str(doc, "PasswordHash"),
            SecurityStamp = Str(doc, "SecurityStamp") ?? Guid.NewGuid().ToString("N"),
            ConcurrencyStamp = Guid.NewGuid().ToString(),
            LockoutEnabled = true,
            DisplayName = userName.Split('@')[0],
            CreatedUtc = now,
        };
        platform.Users.Add(u);
        Console.WriteLine($"  user: created {userName} (existing password kept)");
    }
    else Console.WriteLine($"  user: {userName} already exists");
    usersByEmail[userName] = u;
    if (u.Email is not null) usersByEmail[u.Email] = u;
}
if (!dryRun) await platform.SaveChangesAsync();

// Portal roles: the system roles have fixed ids (seeded by the PortalCore migration).
async Task GrantAsync(AppUser u, Guid roleId, Guid? plantId)
{
    if (await platform.PortalUserRoles.AnyAsync(a => a.UserId == u.Id && a.RoleId == roleId && a.PlantId == plantId)) return;
    platform.PortalUserRoles.Add(new PlantDigitalization.Platform.Portal.UserRole { UserId = u.Id, RoleId = roleId, PlantId = plantId, CreatedUtc = now });
}

// --------------------------------------------------------------- access
foreach (var doc in await mongo.GetCollection<BsonDocument>("UserMachineAccess").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync())
{
    var email = Str(doc, "Email") ?? Str(doc, "_id") ?? "";
    if (!usersByEmail.TryGetValue(email, out var u))
    {
        Console.WriteLine($"  access: {email} has machine access but no login in the old system; skipped (create the user in the new app)");
        continue;
    }

    var isAdmin = Bool(doc, "IsAdmin") ?? Bool(doc, "isAdmin") ?? false;
    var numbers = (doc.GetValue("MachineNumbers", null) ?? doc.GetValue("machineNumbers", new BsonArray())).AsBsonArray
        .Select(v => v.IsNumeric ? (int)v.ToDouble() : 0).Where(n => n > 0).ToList();

    if (isAdmin)
    {
        await GrantAsync(u, Roles.PlantAdminId, plant.Id);
        Console.WriteLine($"  access: {email} -> Plant Admin of {plant.Code}");
    }
    else
    {
        await GrantAsync(u, Roles.OperatorId, plant.Id);
        foreach (var n in numbers.Where(byNumber.ContainsKey))
        {
            var machineId = byNumber[n].Id;
            // The operator's machines are their data scope in Machine Monitoring.
            var value = machineId.ToString();
            if (!await platform.UserDataScopes.AnyAsync(a => a.UserId == u.Id && a.ModuleKey == "monitoring" && a.ScopeType == "machine" && a.ScopeValue == value))
                platform.UserDataScopes.Add(new PlantDigitalization.Platform.Portal.UserDataScope { UserId = u.Id, ModuleKey = "monitoring", ScopeType = "machine", ScopeValue = value, CreatedUtc = now });
        }
        Console.WriteLine($"  access: {email} -> Operator of {plant.Code}, machines {string.Join(", ", numbers)}");
    }
}

if (opts.TryGetValue("super-admin", out var superAdmin))
{
    if (usersByEmail.TryGetValue(superAdmin, out var su) || await platform.Users.FirstOrDefaultAsync(x => x.NormalizedUserName == superAdmin.ToUpperInvariant()) is { } su2 && (su = su2) is not null)
    {
        await GrantAsync(su, Roles.SuperAdminId, null);
        Console.WriteLine($"  access: {superAdmin} -> Super Admin");
    }
    else Console.WriteLine($"  access: --super-admin {superAdmin} not found");
}

if (!dryRun)
{
    await platform.SaveChangesAsync();
    await monitoring.SaveChangesAsync();
}

// --------------------------------------------------------------- layout
if (!await monitoring.Layouts.AnyAsync(l => l.PlantId == plant.Id) && byNumber.Count > 0)
{
    var input = LayoutService.DefaultFor(plant.Id, byNumber.Values.ToList());
    var layout = new FloorLayout { PlantId = plant.Id, Name = input.Name, Rows = input.Rows, Columns = input.Columns, IsDefault = true, UpdatedUtc = now };
    layout.Cells.AddRange(input.Cells.Select(c => new FloorLayoutCell { LayoutId = layout.Id, Row = c.Row, Column = c.Column, MachineId = c.MachineId }));
    monitoring.Layouts.Add(layout);
    Console.WriteLine($"  layout: created '{layout.Name}' {layout.Rows} x {layout.Columns} with {layout.Cells.Count} machines");
    if (!dryRun) await monitoring.SaveChangesAsync();
}

if (!dryRun)
{
    // A running ingestion service reloads its topics, and open boards refetch.
    await PlantDigitalization.Modules.MachineMonitoring.Live.PgNotify.SendAsync(dataSource,
        PlantDigitalization.Modules.MachineMonitoring.Live.NotificationChannels.MonitoringConfig,
        PlantDigitalization.Modules.MachineMonitoring.Live.NotificationChannels.MachinesChanged);
}

Console.WriteLine(dryRun ? "Dry run complete." : "Import complete. A running system has been told to reload its machines.");
return 0;

// ---------------------------------------------------------------- helpers
static Dictionary<string, string> ParseArgs(string[] a)
{
    var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < a.Length; i++)
    {
        if (!a[i].StartsWith("--")) continue;
        var key = a[i][2..];
        d[key] = i + 1 < a.Length && !a[i + 1].StartsWith("--") ? a[++i] : "true";
    }
    return d;
}

static BsonValue? Get(BsonDocument d, string name) =>
    d.Elements.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

static string? Str(BsonDocument d, string name) => Get(d, name) is { IsString: true } v ? v.AsString : Get(d, name) is { IsObjectId: true } o ? o.ToString() : null;
static int Int(BsonDocument d, string name) => Get(d, name) is { IsNumeric: true } v ? (int)v.ToDouble() : 0;
static int? NullableInt(BsonDocument d, string name) => Get(d, name) is { IsNumeric: true } v ? (int)v.ToDouble() : null;
static long? Long(BsonDocument d, string name) => Get(d, name) is { IsNumeric: true } v ? (long)v.ToDouble() : null;
static bool? Bool(BsonDocument d, string name) => Get(d, name) is { IsBoolean: true } v ? v.AsBoolean : null;
static DateTime? Date(BsonDocument d, string name)
{
    if (Get(d, name) is not { IsValidDateTime: true } v) return null;
    var t = v.ToUniversalTime();
    // The old store used DateTime.MinValue for "never".
    return t.Year < 2000 ? null : DateTime.SpecifyKind(new DateTime(t.Ticks - t.Ticks % 10), DateTimeKind.Utc);
}

static async Task WriteNullable<T>(NpgsqlBinaryImporter w, T? value, NpgsqlDbType type)
{
    if (value is null) await w.WriteNullAsync(); else await w.WriteAsync(value, type);
}

internal static class BuilderExtensions
{
    public static T Also<T>(this T value, Action<T> action) { action(value); return value; }
}
