using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.FileProviders;
using PlantDigitalization.Api.Endpoints;
using PlantDigitalization.Api.Live;
using PlantDigitalization.Api.Startup;
using PlantDigitalization.Modules.MachineMonitoring;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.MachineMonitoring.Live;
using PlantDigitalization.Modules.Production;
using PlantDigitalization.Demo;
using PlantDigitalization.Platform;
using PlantDigitalization.Platform.Branding;
using PlantDigitalization.Platform.Configuration;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Security;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Secrets never live in appsettings.json: user secrets in development, and in production
// environment variables or a DPAPI-protected file only this server can decrypt.
builder.Configuration.AddProtectedSecretsFile(
    builder.Configuration["Secrets:File"] ?? Path.Combine(builder.Environment.ContentRootPath, ProtectedSecretsConfiguration.DefaultFileName));
builder.Configuration.AddEnvironmentVariables();

builder.Host.UseSerilog((ctx, services, log) => log
    .ReadFrom.Configuration(ctx.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(Path.Combine(ctx.Configuration["Logging:Path"] ?? Path.Combine(ctx.HostingEnvironment.ContentRootPath, "logs"), "api-.log"),
        rollingInterval: RollingInterval.Day, retainedFileCountLimit: 180, shared: true));

var services = builder.Services;
services.Configure<BrandingOptions>(builder.Configuration.GetSection(BrandingOptions.SectionName));
services.AddPlatformCore(builder.Configuration);

// ---- identity: user name and password now; the cookie scheme stays when Active Directory is added later
services.AddIdentityCore<AppUser>(o =>
    {
        o.Password.RequiredLength = 10;
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        o.Lockout.AllowedForNewUsers = true;
        o.User.RequireUniqueEmail = false;
    })
    .AddEntityFrameworkStores<PlatformDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders()
    .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>();

services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = ".PlantDigitalization.Auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromHours(builder.Configuration.GetValue("Auth:SessionHours", 12));
    o.SlidingExpiration = true;
    // An API answers 401/403; it never redirects to a login page.
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
});

services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
services.AddScoped<IAuthorizationHandler, PermissionHandler>();
services.AddAuthorization();

var dp = services.AddDataProtection().SetApplicationName("PlantDigitalization");
var keysPath = builder.Configuration["DataProtection:KeysPath"];
dp.PersistKeysToFileSystem(new DirectoryInfo(string.IsNullOrWhiteSpace(keysPath)
    ? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys") : keysPath));
if (OperatingSystem.IsWindows()) dp.ProtectKeysWithDpapi(protectToLocalMachine: true);

services.AddAntiforgery(o =>
{
    o.HeaderName = "X-XSRF-TOKEN";
    o.Cookie.Name = ".PlantDigitalization.Antiforgery";
    o.Cookie.SameSite = SameSiteMode.Strict;
});

services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(AuthEndpoints.LoginRateLimit, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

services.AddProblemDetails();
services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
services.AddSignalR(o =>
{
    // Wall tablets sleep and Wi-Fi drops; be patient before giving up on a client.
    o.ClientTimeoutInterval = TimeSpan.FromSeconds(60);
    o.KeepAliveInterval = TimeSpan.FromSeconds(15);
});

// ---- Machine Monitoring module
services.AddMachineMonitoringApi();
services.AddSingleton<LiveStateSeeder>();
services.AddHostedService(sp => sp.GetRequiredService<LiveStateSeeder>());
services.AddSingleton<INotificationResync>(sp => sp.GetRequiredService<LiveStateSeeder>());
services.AddSingleton<INotificationHandler, MachineStateBroadcaster>();
services.AddSingleton<INotificationHandler, ConfigBroadcaster>();
services.AddMachineMonitoringCore(builder.Configuration);
var runIngestion = builder.Configuration.GetValue("Ingestion:RunInApi", false);
if (runIngestion) services.AddMachineIngestion();

// ---- Production module (counts, shifts, OEE, downtime reasons, SAP orders and confirmations)
services.AddProductionModule(builder.Configuration, runIngestion);

// ---- Demo instance only: sample plant, history, live machine simulator and a stand-in SAP system
services.AddDemo(builder.Configuration);

// Behind a reverse proxy (nginx on Linux), trust its scheme and client address.
services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
    o.KnownProxies.Add(System.Net.IPAddress.Loopback);
    o.KnownProxies.Add(System.Net.IPAddress.IPv6Loopback);
});

var app = builder.Build();

await DatabaseInitializer.InitialiseAsync(app);
await app.InitialiseDemoAsync();

// Mounted under a path (for example /gna-gears) when nginx serves several applications on one domain.
if (builder.Configuration["PathBase"] is { Length: > 1 } pathBase) app.UsePathBase(pathBase);
app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSerilogRequestLogging(o => o.GetLevel = (ctx, _, ex) =>
    ex is not null || ctx.Response.StatusCode >= 500 ? Serilog.Events.LogEventLevel.Error
    : ctx.Request.Path.StartsWithSegments("/api") ? Serilog.Events.LogEventLevel.Information
    : Serilog.Events.LogEventLevel.Debug);
app.UseSecurityHeaders();

app.UseDefaultFiles();
app.UseStaticFiles();
var brandingFolder = Path.Combine(app.Environment.ContentRootPath, "branding");
Directory.CreateDirectory(brandingFolder);
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(brandingFolder), RequestPath = "/branding" });

// Routing must run after UsePathBase, or routes are matched against the un-stripped path behind a sub-path proxy.
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseApiAntiforgery();

app.MapAuthEndpoints();
app.MapMonitoringEndpoints();
app.MapAdminEndpoints();
app.MapProductionEndpoints();
app.MapCheckSheetEndpoints();
app.MapJobEndpoints();
app.MapDemoEndpoints();
app.MapHub<MonitoringHub>("/hubs/monitoring");

// Unknown /api routes are 404s, not the SPA.
app.Map("/api/{**rest}", () => Results.NotFound());

// The SPA's entry page, with <base href> set to wherever IIS mounted the application.
var indexPath = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), "index.html");
app.MapFallback(async (HttpContext ctx) =>
{
    if (!File.Exists(indexPath)) return Results.Text("The web app has not been built. Run 'npm run build' in the web folder.", "text/plain", statusCode: 503);
    var html = await File.ReadAllTextAsync(indexPath);
    var baseHref = (ctx.Request.PathBase.HasValue ? ctx.Request.PathBase.Value : "") + "/";
    ctx.Response.Headers.CacheControl = "no-cache";
    return Results.Content(html.Replace("<base href=\"/\" />", $"<base href=\"{baseHref}\" />"), "text/html");
});

app.Run();

public partial class Program;
