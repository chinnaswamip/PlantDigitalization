# Plant Digitalization

One portal for a plant's digitalization modules, built by Tracium Technologies: **one app, one sign-in,
one database**. After signing in, everyone lands on Home (or straight in their only module). The launcher
(grid icon, top right) lists only the modules the user may open. Inside a module, people see only the data
their roles and data scope allow.

The first registered module is **Machine Monitoring**: live tower-lamp status from Tracium IoT controllers,
admin-configurable floor boards, reports and machine health. New modules plug in without touching sign-in,
launcher or access-control code. See [docs/architecture.md](docs/architecture.md) §10.

## What is in this repository

| Path | What it is |
|---|---|
| `src/PlantDigitalization.Platform` | Core: sign-in and server-side sessions, users, roles, permissions, data scope, module registry and launcher, audit trail, secure uploads, organisation, branding, protected secrets |
| `src/PlantDigitalization.Platform.Contracts` | The only core assembly a module may reference: module manifest, access profile and data scope, audit writer, approval guard, upload and organisation interfaces |
| `src/PlantDigitalization.Modules.MachineMonitoring` | Machine Monitoring: status engine, MQTT ingestion, reports, layouts, health, and its API |
| `src/PlantDigitalization.Modules.CheckSheets` | Check Sheets module (shell ready; requirements in [docs/modules/checksheets.md](docs/modules/checksheets.md)) |
| `src/PlantDigitalization.Modules.Sample` | Reference module (off in production): requests with plant/line/own scope, approval and attachments. Copy it to start a new module |
| `src/PlantDigitalization.Api` | ASP.NET Core host for IIS: REST API, SignalR hub, serves the web app |
| `src/PlantDigitalization.Ingestion` | Windows service that runs MQTT ingestion on its own |
| `web/` | React + TypeScript web app (builds into the API's `wwwroot`). Shell and admin in `src/`, each module in `src/modules/<key>/`, loaded only when opened |
| `web/lint/` | ESLint with security rules (its own TypeScript 6 toolchain, because typescript-eslint does not support TypeScript 7 yet) |
| `tools/PlantDigitalization.MongoImport` | One-off import from the original Machine Monitor (MongoDB) |
| `tools/PlantDigitalization.Secrets` | Encrypts the production secrets file with Windows DPAPI |
| `tests/PlantDigitalization.Tests` | Unit tests (status rules, reports, permission resolution, data scope, landing, passwords, uploads) and API tests against PostgreSQL (every endpoint 401/403, scope/IDOR, approvals, sessions, CSRF, uploads) |
| `docs/` | [Architecture](docs/architecture.md), [security checklist](docs/security-checklist.md), configuration, deployment and security notes |

## Technology

.NET 10 (LTS) · ASP.NET Core · SignalR · EF Core with PostgreSQL 18 · MQTTnet · React 19 + TypeScript + Vite ·
Serilog · ClosedXML · Argon2id (Konscious). Hosted on Windows Server with IIS; ingestion as a Windows service.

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

Prerequisites: .NET SDK 10, Node 22+, PostgreSQL 18, and an MQTT broker (Mosquitto) on localhost, only to receive machine data.

```powershell
# 1. Secrets for development (stored in your user profile, never in the repo)
dotnet user-secrets set "ConnectionStrings:PlantDigitalization" "Host=127.0.0.1;Database=plant_digitalization;Username=plantdig;Password=..." --project src/PlantDigitalization.Api
dotnet user-secrets set "Seed:Password" "<a long development passphrase>" --project src/PlantDigitalization.Api

# 2. Build the web app into the API's wwwroot
cd web; npm ci; npm run build; cd ..

# 3. Start (migrates the database, registers the modules, seeds the test users)
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project src/PlantDigitalization.Api --urls http://127.0.0.1:5080
```

Open http://127.0.0.1:5080. In Development, the Sample module is on, and these test users are created with the
`Seed:Password` passphrase:

| User | Has | Lands on |
|---|---|---|
| `dev.admin` | Super Admin | Home, with every module and Administration |
| `single.module` | Supervisor in the DEV plant | straight into Machine Monitoring |
| `multi.module` | Supervisor + Sample requester | Home, with two modules |
| `checks.user` | Check sheet filler | straight into Check Sheets |
| `no.module` | no roles | "No modules assigned" |

For production, set `Bootstrap:SuperAdmin:UserName` / `Password` instead. That creates the first Super Admin on
an empty database, who must change the password at first sign-in. For front-end work, `npm run dev` in `web/`
serves on port 5173 and proxies to the API.

## Tests and checks

```powershell
# All tests. The API tests need a PostgreSQL login that may create databases; each run uses a throwaway database.
$env:PD_TEST_PG = "Host=127.0.0.1;Port=5432;Username=postgres;Password=..."
dotnet test --project tests/PlantDigitalization.Tests

cd web
npm run lint        # ESLint with security rules, 0 warnings allowed
npm run audit       # npm vulnerability scan (web and lint toolchains)
cd ..
dotnet list PlantDigitalization.slnx package --vulnerable --include-transitive
```

Without `PD_TEST_PG` the API tests are skipped and the unit tests still run. The .NET build runs the security
analyzers and fails on vulnerable NuGet packages.

## Adding a module

Build it as its own project that references `PlantDigitalization.Platform.Contracts` only. Register it with one line
in `src/PlantDigitalization.Api/Program.cs`, and add one line to `web/src/modules/registry.ts`. Then, in Administration,
put its permissions into a role and grant the role. The step-by-step guide is in
[docs/architecture.md](docs/architecture.md) §10; the Sample module is a working example.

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
