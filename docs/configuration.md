# Configuration and secrets

## Where settings come from

In order, later sources win:

1. `appsettings.json`: non-secret defaults, committed.
2. `appsettings.{Environment}.json`.
3. **User secrets**, Development only, stored in `%APPDATA%\Microsoft\UserSecrets\plant-digitalization-dev`.
   The API, ingestion service and import tool share them.
4. **Protected secrets file**, production: `secrets.protected.json` next to the executable, encrypted
   with Windows DPAPI for the local machine. It is useless on any other server.
5. **Environment variables**, for example `ConnectionStrings__PlantDigitalization`.

Nothing secret ever goes into `appsettings.json`. `.gitignore` blocks `secrets*.json` and `*.protected.json`.

## Secrets

| Key | Used by | Notes |
|---|---|---|
| `ConnectionStrings:PlantDigitalization` | API, ingestion, import | Npgsql connection string |
| `Mqtt:Password` | ingestion | broker account for this service |
| `Bootstrap:SuperAdmin:UserName` / `Password` | API | only used on an empty database; must be changed at first sign-in |

### Creating the production secrets file

On the target server, as an administrator:

```powershell
@'
{
  "ConnectionStrings": { "PlantDigitalization": "Host=db-server;Database=plant_digitalization;Username=plantdig_app;Password=...;SSL Mode=Require" },
  "Mqtt": { "Password": "..." },
  "Bootstrap": { "SuperAdmin": { "UserName": "superadmin", "Password": "..." } }
}
'@ | Set-Content secrets.json
.\PlantDigitalization.Secrets.exe protect secrets.json C:\Sites\PlantDigitalization\secrets.protected.json
.\PlantDigitalization.Secrets.exe keys C:\Sites\PlantDigitalization\secrets.protected.json   # lists names only
```

The plain `secrets.json` is deleted after protecting. Copy the protected file to the ingestion
service folder as well, or point both at one file with `Secrets:File`.

## Non-secret settings

| Section | Key | Default | Meaning |
|---|---|---|---|
| `Branding:Customer` | `Name`, `ShortName`, `Site`, `Department` | YKK values | Shown in the header, login page, reports |
| | `LogoFile` | `customer-logo.png` | file in the `branding` folder |
| | `PrimaryColor` | `#0072BC` | header tabs, buttons |
| `Branding:Vendor` | `Name`, `LegalSuffix`, `LogoFile`, `Website`, `SupportEmail` | Tracium (`tracium-logo.svg`) | "[logo] Product" footer and report credit. Prefer an SVG logo: it stays sharp at footer size |
| `Monitoring` | `HeartbeatIntervalSeconds` | 60 | controller heartbeat cadence |
| | `OfflineThresholdSeconds` | 180 | silence before a machine is offline |
| | `HeartbeatRetentionDays` | 90 | raw heartbeats kept; lamp and connectivity history are kept forever |
| | `BlinkGapThresholdSeconds` / `MinTogglesForBlink` | 3 / 2 | blink detection |
| | `TickSeconds` | 5 | how often blink settling and offline detection run |
| `Mqtt` | `Host`, `Port`, `Username`, `UseTls`, `AllowUntrustedCertificate` | | `Port` 1883 for existing controllers, 8883 with `UseTls` |
| `Ingestion` | `RunInApi` | false | true only for development or a very small site |
| `Database` | `MigrateOnStartup` | true | set false where a DBA applies migrations |
| `Auth` | `IdleMinutes` / `AbsoluteHours` | 30 / 12 | default session timeouts; a role may set its own (Administration → Roles), the shortest set on a user's roles applies |
| | `CookieName` | `__Host-pd.session` | session cookie. Keep the `__Host-` prefix; use a plain name only when the app shares a host with other apps under different paths |
| | `MaxFailedAttempts` / `LockoutMinutes` | 5 / 15 | account lockout |
| `RateLimits` | `LoginPerMinute`, `SensitivePerMinute`, `ApiPerMinute` | 10, 5, 600 | per address (sign-in, password reset) and per user (all API calls) |
| `Portal` | `ActivateNewModules` | true | a newly installed module starts active; nobody can open it until granted a role with its permissions |
| | `SampleModule` | false | the reference module; switch on only for development and training |
| `Storage` | `Root` | `App_Data\files` | uploaded files, outside the web root; the app pool needs Modify, nothing needs Execute |
| `Seed` | `TestUsers`, `Password` | off | Development only: test users for every launcher case (see README) |
| `DataProtection` | `KeysPath` | `App_Data\keys` | cookie keys; DPAPI-protected on Windows |
| `Logging` | `Path` | `logs` | daily rolling log files, 180 days kept |

## Changing the customer

1. Put the customer's logo in `branding\` (PNG, transparent background works best).
2. Edit `Branding:Customer` in `appsettings.json` on the server.
3. Recycle the IIS application pool. No rebuild is needed.
