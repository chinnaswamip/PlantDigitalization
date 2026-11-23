using PlantDigitalization.Modules.MachineMonitoring;
using PlantDigitalization.Platform;
using PlantDigitalization.Platform.Configuration;
using Serilog;

// The machine data pipeline, as its own Windows service so it keeps running
// independently of the web application's restarts and recycles.
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(o => o.ServiceName = "PlantDigitalization.Ingestion");
builder.Configuration.AddProtectedSecretsFile(
    builder.Configuration["Secrets:File"] ?? Path.Combine(AppContext.BaseDirectory, ProtectedSecretsConfiguration.DefaultFileName));
builder.Configuration.AddEnvironmentVariables();

builder.Services.AddSerilog((services, log) => log
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(Path.Combine(builder.Configuration["Logging:Path"] ?? Path.Combine(AppContext.BaseDirectory, "logs"), "ingestion-.log"),
        rollingInterval: RollingInterval.Day, retainedFileCountLimit: 180, shared: true));

builder.Services.AddPlatformCore(builder.Configuration);
builder.Services.AddMachineMonitoringCore(builder.Configuration);
builder.Services.AddMachineIngestion();

builder.Build().Run();
