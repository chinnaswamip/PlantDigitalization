# Plant Digitalization

One platform for a plant's digitalization modules, built by Tracium Technologies.
Module 1 is **Machine Monitoring**: live tower-lamp status from Tracium IoT controllers,
admin-configurable floor boards, daily reports, machine health, users and roles.
Further modules (Check Sheets, Scheduler, …) are added to the same platform.

## What is in this repository

| Path | What it is |
|---|---|
| `src/PlantDigitalization.Platform` | Shared core: plants/sections/lines, users, roles and permissions, audit trail, branding, protected secrets |
| `src/PlantDigitalization.Modules.MachineMonitoring` | Module 1: status engine, MQTT ingestion, reports, layouts, health |
| `src/PlantDigitalization.Api` | ASP.NET Core host for IIS: REST API, SignalR hub, serves the web app |
| `src/PlantDigitalization.Modules.Production` | Module 2: part counts, shifts, OEE, downtime reasons, production orders, SAP S/4HANA connector |
| `src/PlantDigitalization.Demo` | Demo instance only (`Demo:Enabled`): sample plant with history, live machine simulator, stand-in S/4HANA |
| `src/PlantDigitalization.Ingestion` | Windows service that runs MQTT ingestion on its own |
| `web/` | React + TypeScript web app (builds into the API's `wwwroot`) |
| `tools/PlantDigitalization.MongoImport` | One-off import from the original Machine Monitor (MongoDB) |
| `tools/PlantDigitalization.Secrets` | Encrypts the production secrets file with Windows DPAPI |
| `tests/PlantDigitalization.Tests` | Unit tests for the status rules, report maths, access and audit chain |
| `docs/` | Configuration, deployment and security notes |
| `deploy/linux/` | Package build and install script for the Linux demo server |

## Technology

.NET 10 (LTS) · ASP.NET Core · SignalR · EF Core with PostgreSQL 18 · MQTTnet · React 19 + TypeScript + Vite ·
Serilog · ClosedXML. Hosted on Windows Server with IIS; ingestion as a Windows service.

## Architecture in short

```
IoT controllers --MQTT--> Ingestion service --(one transaction: state + history + NOTIFY)--> PostgreSQL
                                                                                                |
Browser / tablet <--SignalR-- API (live cache) <---------------- LISTEN ------------------------+
```

* **Single writer.** Ingestion applies every message, tick and reload through one ordered queue, so
  machine state has no races. It persists the state, any history rows and a `pg_notify` in one
  transaction, so screens only ever hear about saved changes.
* **No extra broker.** PostgreSQL `LISTEN/NOTIFY` carries changes from ingestion to the API, so a
  site runs PostgreSQL, IIS, Mosquitto and two .NET processes. Nothing else.
* **Rules kept from the original Machine Monitor**: lamp topics carry `LAMP_ON`/`LAMP_OFF`; the
  heartbeat CSV reconciles missed lamp changes; offline after 180 s of silence; blink when toggles
  are under 3 s apart; red = stopped, yellow = warning (counted as running time), green = running,
  no lamp = idle.
* **Access is enforced on the server**, per plant. Operators only receive machines assigned to them,
  in API responses and in live updates.

## Run it locally

Prerequisites: .NET SDK 10, Node 22+, PostgreSQL 18, an MQTT broker (Mosquitto) on localhost.

```powershell
# 1. Secrets for development (stored in your user profile, never in the repo)
dotnet user-secrets set "ConnectionStrings:PlantDigitalization" "Host=127.0.0.1;Database=plant_digitalization;Username=plantdig;Password=..." --project src/PlantDigitalization.Api
dotnet user-secrets set "Bootstrap:SuperAdmin:UserName" "superadmin" --project src/PlantDigitalization.Api
dotnet user-secrets set "Bootstrap:SuperAdmin:Password" "<a long first password>" --project src/PlantDigitalization.Api

# 2. Build the web app into the API's wwwroot
cd web; npm install; npm run build; cd ..

# 3. Start (migrates the database and creates the first Super Admin on an empty database)
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project src/PlantDigitalization.Api --urls http://127.0.0.1:5080
```

Open http://127.0.0.1:5080. In Development, ingestion runs inside the API (`Ingestion:RunInApi`).
For front-end work, `npm run dev` in `web/` serves on port 5173 and proxies to the API.

Tests: `dotnet test --project tests/PlantDigitalization.Tests`

## Import an existing Machine Monitor installation

```powershell
dotnet run --project tools/PlantDigitalization.MongoImport -- `
  --mongo mongodb://127.0.0.1:27017 --mongo-db MachineMonitorProd `
  --plant-code YKK-BAWAL --plant-name "YKK India - Bawal" --time-zone Asia/Kolkata `
  --super-admin demo@traciumtech.com --dry-run
```

Remove `--dry-run` to write. It brings machines with their exact topics, live states, all lamp and
connectivity history, the last 90 days of heartbeats, users with their existing passwords, and
machine access. It is safe to re-run.

## White-label

Customer name, site, colour and logo come from the `Branding` section and the files in
`src/PlantDigitalization.Api/branding`. A new customer needs no code change. See `docs/configuration.md`.

## Production module

* **Part counts** arrive on `{prefix}/count` next to the lamp and heartbeat topics (`good=1,reject=0`, `PART`, `REJECT` or a number),
  from a conventional machine's part sensor or from a CNC controller read by the edge gateway (OPC UA, MTConnect, FOCAS).
* **OEE** = availability × performance × quality per machine and shift. Planned production time is the elapsed shift less the
  planned break and stops with a planned reason. Run time comes from the same segments as the Performance reports; performance
  uses the standard cycle time of the SAP routing for the order running at the time. Sums are always recomputed from minutes.
* **Downtime reasons**: stops of 2 minutes or more ask for a reason (operator tablet, machine panel or Downtime page); shorter
  ones are minor stops. Every entry is audited.
* **SAP S/4HANA**: released production orders are read from `API_PRODUCTION_ORDER_2_SRV` and routed to machines by work
  centre; at each shift end, yield, scrap and machine time per order are posted to `API_PROD_ORDER_CONFIRMATION_2_SRV`
  (CSRF token, retries, integration log). Configure the `Sap` section; the password is a secret.

## Demo instance (GNA Gears)

`ASPNETCORE_ENVIRONMENT=Demo` loads `appsettings.Demo.json`: GNA Gears branding, 16 machines (CNC and conventional),
30 days of generated history, a live simulator publishing over MQTT, and a stand-in S/4HANA at `/sap-mock` that the real
connector talks to. Secrets (connection string, `Demo:UserPassword`, `Sap:Password`) come from environment variables.
Linux server: `deploy/linux/build-package.ps1` builds `artifacts/gna-demo-<date>.zip`; upload it with
`deploy/linux/install-gna-demo.sh` and run `sudo bash install-gna-demo.sh` (serves https://demo.traciumtech.com/gna-gears/).
