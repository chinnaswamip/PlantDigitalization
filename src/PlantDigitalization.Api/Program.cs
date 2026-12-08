using Microsoft.AspNetCore.HttpOverrides;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using PlantDigitalization.Api.Endpoints;
using PlantDigitalization.Api.Live;
using PlantDigitalization.Api.Startup;
using PlantDigitalization.Modules.MachineMonitoring;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.MachineMonitoring.Live;
using PlantDigitalization.Platform;
using PlantDigitalization.Platform.Configuration;
using PlantDigitalization.Platform.Contracts;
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

builder.WebHost.ConfigureKestrel(k => k.AddServerHeader = false);

builder.Host.UseSerilog((ctx, services, log) => log
    .ReadFrom.Configuration(ctx.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(Path.Combine(ctx.Configuration["Logging:Path"] ?? Path.Combine(ctx.HostingEnvironment.ContentRootPath, "logs"), "api-.log"),
        rollingInterval: RollingInterval.Day, retainedFileCountLimit: 180, shared: true));

var services = builder.Services;
var config = builder.Configuration;
services.AddPlatformCore(config);
services.AddEmailDispatcher();

// ---- modules: one line each. Login, launcher and access control need no change when one is added.
services.AddPortalModule(new MonitoringPortalModule(), config);
services.AddPortalModule(new PlantDigitalization.Modules.CheckSheets.CheckSheetsModule(), config);
foreach (var module in PortalModules.Optional(config)) services.AddPortalModule(module, config);

// ---- identity: Argon2id hashes, ASVS password rules, lockout; sessions are kept on the server
services.AddScoped<IPasswordHasher<AppUser>, Argon2PasswordHasher>();
services.AddIdentityCore<AppUser>(o =>
    {
        o.Password.RequiredLength = PasswordPolicyValidator.MinLength;
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Password.RequiredUniqueChars = 1;
        o.Lockout.MaxFailedAccessAttempts = config.GetValue("Auth:MaxFailedAttempts", 5);
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(config.GetValue("Auth:LockoutMinutes", 15));
        o.Lockout.AllowedForNewUsers = true;
        o.User.RequireUniqueEmail = false;
    })
    .AddEntityFrameworkStores<PlatformDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders()
    .AddPasswordValidator<PasswordPolicyValidator>()
    .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>();

services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
services.AddSingleton<ITicketStore, DbTicketStore>();
var sessionOptions = config.GetSection(AuthSessionOptions.SectionName).Get<AuthSessionOptions>() ?? new AuthSessionOptions();
services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
    .Configure<ITicketStore>((o, store) =>
    {
        SessionService.Configure(o, sessionOptions, builder.Environment.IsDevelopment());
        o.SessionStore = store;
        // An API answers 401/403; it never redirects to a login page.
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
        // Session validity is checked against the server row on every request; the security stamp check is not needed.
        o.Events.OnValidatePrincipal = _ => Task.CompletedTask;
    });

services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
services.AddScoped<IAuthorizationHandler, PermissionHandler>();
// Deny by default: an endpoint without its own rule still needs a signed-in user.
services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var dp = services.AddDataProtection().SetApplicationName("PlantDigitalization");
var keysPath = config["DataProtection:KeysPath"];
dp.PersistKeysToFileSystem(new DirectoryInfo(string.IsNullOrWhiteSpace(keysPath)
    ? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys") : keysPath));
if (OperatingSystem.IsWindows()) dp.ProtectKeysWithDpapi(protectToLocalMachine: true);

services.AddAntiforgery(o =>
{
    o.HeaderName = "X-XSRF-TOKEN";
    o.Cookie.Name = config["Auth:AntiforgeryCookieName"] is { Length: > 0 } afName ? afName : ".PlantDigitalization.Antiforgery";
    // several instances on one domain (behind a reverse proxy, each under its own path) keep their own cookie
    if (config["PathBase"] is { Length: > 0 } afPath) o.Cookie.Path = afPath;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
});

services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(AuthEndpoints.LoginRateLimit, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.GetClientIp() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:LoginPerMinute", 10), Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy(AuthEndpoints.SensitiveRateLimit, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.GetClientIp() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:SensitivePerMinute", 5), Window = TimeSpan.FromMinutes(1) }));
    // Every API call: per signed-in user, else per address.
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        !ctx.Request.Path.StartsWithSegments("/api")
            ? RateLimitPartition.GetNoLimiter("static")
            : RateLimitPartition.GetFixedWindowLimiter(
                ctx.User.GetUserId()?.ToString() ?? ctx.GetClientIp() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:ApiPerMinute", 600), Window = TimeSpan.FromMinutes(1) }));
});

services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
{
    // A correlation id the user can quote; details stay in the server log.
    ctx.ProblemDetails.Extensions["correlationId"] = PlantDigitalization.Platform.Portal.RequestAuditWriter.CorrelationId(ctx.HttpContext);
    ctx.ProblemDetails.Extensions.Remove("exception");
    ctx.ProblemDetails.Detail = ctx.ProblemDetails.Status >= 500 ? null : ctx.ProblemDetails.Detail;
});
services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    // Reject request bodies with fields the endpoint does not expect.
    o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
});
services.AddSignalR(o =>
{
    // Wall tablets sleep and Wi-Fi drops; be patient before giving up on a client.
    o.ClientTimeoutInterval = TimeSpan.FromSeconds(60);
    o.KeepAliveInterval = TimeSpan.FromSeconds(15);
});

// ---- Machine Monitoring live updates (hosted by the web app)
services.AddSingleton<LiveStateSeeder>();
services.AddHostedService(sp => sp.GetRequiredService<LiveStateSeeder>());
services.AddSingleton<INotificationResync>(sp => sp.GetRequiredService<LiveStateSeeder>());
services.AddSingleton<INotificationHandler, MachineStateBroadcaster>();
services.AddSingleton<INotificationHandler, ConfigBroadcaster>();
if (config.GetValue("Ingestion:RunInApi", false)) services.AddMachineIngestion();

// Behind a reverse proxy (nginx) on this machine: take the client address and https from its X-Forwarded headers.
// Only proxies on the loopback network are trusted (the default), so a client cannot forge its own address.
services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
});

var app = builder.Build();

if (config.GetValue("ForwardedHeaders:Enabled", false)) app.UseForwardedHeaders();
// Hosted under a sub-path of a shared domain (e.g. /pds); IIS sets this itself, a reverse proxy needs it here.
if (config["PathBase"] is { Length: > 0 } pathBase) app.UsePathBase(pathBase);

await DatabaseInitializer.InitialiseAsync(app);

app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseCorrelationId();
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

app.UseRouting();
SessionService.UseFreshSessionOnSignIn(app, "/api/auth/login", "/api/auth/antiforgery");
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.UseApiAntiforgery();
app.UseAccessDeniedAudit();

app.MapAuthEndpoints();
app.MapPortalEndpoints();
app.MapAdminEndpoints();
app.MapPortalModules();
app.MapHub<MonitoringHub>("/hubs/monitoring", o => o.CloseOnAuthenticationExpiration = true);

// Unknown /api routes are 404s, not the SPA.
app.Map("/api/{**rest}", () => Results.NotFound()).AllowAnonymous();

// The SPA's entry page, with <base href> set to wherever IIS mounted the application.
var indexPath = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), "index.html");
app.MapFallback(async (HttpContext ctx) =>
{
    if (!File.Exists(indexPath)) return Results.Text("The web app has not been built. Run 'npm run build' in the web folder.", "text/plain", statusCode: 503);
    var html = await File.ReadAllTextAsync(indexPath);
    var baseHref = (ctx.Request.PathBase.HasValue ? ctx.Request.PathBase.Value : "") + "/";
    ctx.Response.Headers.CacheControl = "no-cache";
    return Results.Content(html.Replace("<base href=\"/\" />", $"<base href=\"{baseHref}\" />"), "text/html");
}).AllowAnonymous();

app.Run();

public partial class Program;
