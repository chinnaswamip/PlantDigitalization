# Deployment on Windows Server

Target: Windows Server 2022/2025, IIS 10, PostgreSQL 18, Mosquitto 2.

## 1. Server prerequisites

1. Install the **ASP.NET Core 10 Hosting Bundle** (adds the IIS module and runtime). Run `iisreset` afterwards.
2. Install **PostgreSQL 18**, ideally on the data server. Create two roles:
   * `plantdig_owner`: owns the database and runs migrations.
   * `plantdig_app`: what the application logs in as. See `docs/security.md` for its grants.
3. Install **Mosquitto**, with a listener on 8883 using TLS for new controllers. Keep 1883 only while
   existing controllers still need it, restricted by firewall to the machine network.

## 2. Build

On a build machine:

```powershell
cd web; npm ci; npm run build; cd ..
dotnet publish src/PlantDigitalization.Api -c Release -o out/api
dotnet publish src/PlantDigitalization.Ingestion -c Release -o out/ingestion
dotnet publish tools/PlantDigitalization.Secrets -c Release -o out/tools
```

## 3. Web application (IIS)

1. Copy `out/api` to `C:\Sites\PlantDigitalization`.
2. Create an application pool `PlantDigitalization`: **No Managed Code**, Start Mode **AlwaysRunning**,
   Idle Time-out **0**, so the live board never cold-starts.
3. Add the site, or an application such as `/PlantDigitalization` under an existing site. The app
   follows wherever IIS mounts it.
4. Bind HTTPS with the customer's certificate. HTTP should only redirect.
5. Give the application pool identity **Modify** rights on `App_Data` and `logs`, **Read** on the rest.
6. Create `secrets.protected.json` as described in `configuration.md`.
7. Enable **WebSockets** in IIS (Server Roles → Web Server → Application Development → WebSocket Protocol).
   SignalR falls back to long polling without it, but WebSockets is far lighter for many tablets.

8. Remove the framework banners IIS adds (the app already removes its own). In the site's `web.config`, inside `<system.webServer>`:
   ```xml
   <security><requestFiltering removeServerHeader="true" /></security>
   <httpProtocol><customHeaders><remove name="X-Powered-By" /></customHeaders></httpProtocol>
   ```
9. Create the uploads folder (`Storage:Root`, outside the site folder). Give the application pool identity **Modify** on it and nobody **Execute**.

The first start applies migrations, registers the modules (Machine Monitoring, and any others installed) and creates the
bootstrap Super Admin. In production, set `Database:MigrateOnStartup` to `false` and apply migrations as the owner role
(see `docs/security.md`). Module registration still runs at start-up: it is data, not schema.

## 4. Ingestion service

```powershell
Copy-Item out/ingestion C:\Services\PlantDigitalization.Ingestion -Recurse
sc.exe create PlantDigitalization.Ingestion binPath= "C:\Services\PlantDigitalization.Ingestion\PlantDigitalization.Ingestion.exe" start= delayed-auto
sc.exe failure PlantDigitalization.Ingestion reset= 86400 actions= restart/5000/restart/5000/restart/30000
sc.exe start PlantDigitalization.Ingestion
```

Run it under a dedicated low-privilege account, or a gMSA once the server is domain-joined. Set
`Mqtt:Host`, `Port`, `UseTls` and `Username` in its `appsettings.json`, and the password in its protected secrets file.

## 5. Import from the original Machine Monitor (YKK)

```powershell
dotnet PlantDigitalization.MongoImport.dll --mongo mongodb://127.0.0.1:27017 --mongo-db MachineMonitorProd `
  --plant-code YKK-BAWAL --plant-name "YKK India - Bawal" --time-zone Asia/Kolkata --dry-run
```

Check the output, then run it again without `--dry-run`. Users keep their existing passwords.
Old access entries without a login in the old system are listed, so they can be created by hand.

## 6. Upgrades

1. Back up the database.
2. Stop the ingestion service.
3. Replace the files. Keep `appsettings.json`, `secrets.protected.json`, `branding\` and `App_Data\`.
4. Recycle the application pool. Migrations apply on start, or have the DBA run
   `dotnet ef migrations script --idempotent` output as `plantdig_owner`.
5. Start the ingestion service.

## 7. Tablets

The app is a normal web page. To lock a tablet to it, use the device management tool's kiosk or
single-app mode with the site URL. "Keep me signed in" on the login page keeps a wall board signed in.
The board asks the browser to keep the screen awake while it is open.
