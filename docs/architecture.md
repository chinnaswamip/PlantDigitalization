# Portal architecture: one app, one login, many modules

Status: **implemented on branch `portal-foundation`** (December 2026).

Security controls, item by item, are listed in [security-checklist.md](security-checklist.md).

## 1. Starting point and scope

The portal extends the existing platform without changing its stack:

| Layer | Stack |
|---|---|
| Backend | .NET 10 minimal APIs, ASP.NET Core Identity, EF Core |
| Database | PostgreSQL 18, snake_case names, one schema per module |
| Live updates and machine data | SignalR, MQTTnet |
| Frontend | React 19 + TypeScript + Vite, react-router, react-i18next |
| Tests | xUnit v3 |

What changed:

| Before | Now |
|---|---|
| Roles defined in code | Roles, role permissions and user roles in the database. The four old roles are seeded as system roles, and existing grants are migrated. |
| Self-contained cookie | Server-side sessions with idle and absolute timeouts per role, revocable at once |
| PBKDF2 hashes, 10-character minimum | Argon2id with rehash at next sign-in, 12-character minimum, common-password check |
| One web bundle, hard-coded menu | Portal shell: Home, a launcher computed by the server, lazy-loaded modules, access-denied and no-modules pages |
| Machine Monitoring wired into the host | Machine Monitoring is a module: its own manifest and API, and it depends on `Platform.Contracts` only |
| Operators' machines in a module table | Operators' machines are data-scope rules in the core, copied by the migration. The old table is kept, unused. |

**Scope of this work:** the foundation. Machine Monitoring is the first registered module, and a small **Sample** module (off in production) is the worked example for new modules. The Scheduler prototypes are deliberately not ported.

## 2. Shape: a modular monolith

```
                 ┌────────────────────────────── one process (Api host) ──────────────────────────────┐
Browser ──HTTPS──▶  Core (Platform): sign-in · sessions · users · roles · permissions · data scope        │
                 │        module registry · launcher · audit · uploads · organisation · admin API        │
                 │  ┌───────────────────────┐ ┌───────────────────────┐ ┌─────────────────────────────┐  │
                 │  │ /api/monitoring/...   │ │ /api/sample/...       │ │ /api/<next module>/...      │  │
                 │  │ schema "monitoring"   │ │ schema "sample"       │ │ schema "<key>"              │  │
                 │  └───────────────────────┘ └───────────────────────┘ └─────────────────────────────┘  │
                 └──────────────────────────────────────┬─────────────────────────────────────────────────┘
                                                        ▼
                                            PostgreSQL (one database)
```

| Project | References | Holds |
|---|---|---|
| `Platform.Contracts` | ASP.NET Core, EF Core Relational | Interfaces and small types only. The **only** core assembly a module may reference. |
| `Platform` | Contracts | The core implementation |
| `Modules.<Name>` | Contracts only (checked by `ModuleBoundaryTests`) | The module's manifest, services, `DbContext` (own schema) and endpoints |
| `Api` | everything | The host: registers modules (one line each), maps their APIs, serves the web app, hosts SignalR |

The module contract (`src/PlantDigitalization.Platform.Contracts`):

```csharp
public interface IPortalModule                       // Modules.cs
{
    ModuleInfo Info { get; }                         // key, display name, description, icon, sort order; Route = "/" + key
    IReadOnlyList<PermissionInfo> Permissions { get; }   // every key starts with "<module key>."
    IReadOnlyList<string> ScopeTypes { get; }        // "plant", "section", "line", "own", or the module's own ("machine")
    void AddServices(IServiceCollection services, IConfiguration config);
    void MapEndpoints(RouteGroupBuilder api);        // group = /api/<key>, signed-in, module access, validation
    Task InitialiseAsync(IServiceProvider services, bool migrate, CancellationToken ct);             // migrations
    Task<IReadOnlyList<ScopeValue>> ScopeValuesAsync(string scopeType, IServiceProvider services,
        IReadOnlyCollection<Guid> plantIds, CancellationToken ct);  // values for the module's own scope types
}
```

Modules get everything else through Contracts:

| Interface | Gives the module |
|---|---|
| `ICurrentAccess` | The signed-in user's `AccessProfile`: permissions per plant, `ScopeFor(permission)` |
| `DataScope` | `Apply(query)` and `Allows(record)`: row-level filtering inside the query |
| `IAuditWriter` | Writes to the hash-chained audit log |
| `ApprovalGuard` | No self-approval, only pending items, every status change audited |
| `ISecureUploadService`, `ISafeSpreadsheetReader`, `SafeFileResults` | Checked uploads and safe downloads |
| `IOrganisationDirectory` | Plants, sections, lines |
| `IBrandingProvider` | Names for export headers |
| `IModuleDatabase` | Configures the module's `DbContext` like the core's |
| `RequirePermission` / `RequireAnyPermission`, `ModuleResults` | The one guard, and uniform 404/400 answers |

At start-up the host:
1. adds each registered module's services;
2. runs every module's migrations;
3. synchronises `platform.modules` and `platform.permissions` from the manifests (`ModuleRegistrySync`).

The sync inserts new modules and permissions, refreshes their texts, marks missing ones uninstalled or retired, and never deletes. It then maps each module's API under `/api/<key>`, inside a group that requires a signed-in user with access to that module and validates every request object.

## 3. Data model (schema `platform`)

```mermaid
erDiagram
    users ||--o{ user_roles : has
    roles ||--o{ user_roles : "granted as"
    roles ||--o{ role_permissions : bundles
    permissions ||..o{ role_permissions : "by key"
    modules ||--o{ permissions : declares
    users ||--o{ user_data_scopes : "limited by"
    users ||--o{ sessions : owns
    plants ||--o{ user_roles : "scoped to (null = all plants)"
    users ||--o{ audit_log : did

    users { uuid id PK
        text user_name UK
        text password_hash "Argon2id (PHC string)"
        bool is_active
        int access_failed_count
        timestamptz lockout_end
        timestamptz last_sign_in_utc
        timestamptz password_changed_utc
        bool must_change_password
        timestamptz created_utc
        uuid created_by
        timestamptz updated_utc
        uuid updated_by
        timestamptz deactivated_utc }
    modules { text key PK
        text display_name
        text description
        text icon
        text route
        int sort_order
        bool is_active "set by admin"
        bool is_installed "set by start-up sync" }
    permissions { text key PK "monitoring.floor.view"
        text module_key "platform for core"
        text name
        text description
        bool is_retired }
    roles { uuid id PK
        text key UK
        text name
        text description
        bool is_system
        bool is_active
        bool is_global "all plants (Super Admin)"
        bool requires_data_scope "holders see only their scope"
        int idle_timeout_minutes "null = default"
        int absolute_timeout_hours "null = default" }
    role_permissions { uuid role_id FK
        text permission_key }
    user_roles { uuid id PK
        uuid user_id FK
        uuid role_id FK
        uuid plant_id FK "null for global roles" }
    user_data_scopes { uuid id PK
        uuid user_id FK
        text module_key
        text scope_type
        text scope_value "id, or empty for own" }
    sessions { uuid id PK
        bytea token_hash UK "SHA-256 of the cookie key"
        uuid user_id FK
        timestamptz created_utc
        timestamptz last_seen_utc
        int idle_minutes
        timestamptz idle_expires_utc
        timestamptz absolute_expires_utc
        timestamptz revoked_utc
        text revoke_reason
        text ip_address
        text user_agent
        bytea ticket "Data Protection encrypted" }
    audit_log { bigint id PK
        timestamptz timestamp_utc
        uuid user_id
        text module_key
        text action
        text entity_type
        text entity_id
        uuid plant_id
        json details
        text ip_address
        text user_agent
        text correlation_id
        text previous_hash
        text hash }
```

Also in `platform`:
- `stored_files`: metadata of accepted uploads.
- `plants`, `sections`, `lines`: existing tables.
- `user_role_assignments`: the pre-portal table, copied and no longer read.

**Rules:**
- `role_permissions` has no foreign key to `permissions`. A module's permission rows are written at start-up, after migrations run. Retired or unknown keys simply grant nothing.
- Migration `PortalCore` is additive. It seeds the four system roles with fixed ids, copies existing grants, and turns operators' machine assignments into `machine` scope rules (only for users who held nothing but Operator).
- Audit rows written before the portal keep their hash. The new columns join the hash only when set.

## 4. Access: roles, permissions, data scope

- **Permission:** an action a module declares, such as `monitoring.reports.export`.
- **Role:** a bundle of permissions, granted for one plant or (global roles) for all plants.
- **Data scope:** narrows which records those permissions reach.

**Module access:** a user may open a module when the module is active and installed, and the user holds at least one of its live permissions in any plant. This is computed on the server (`AccessService`, `PortalService.ModulesFor`). The launcher, Home and the module API group all use it. Switching a module off drops its permissions, so its API answers 403 at once.

**Landing after sign-in** (`PortalService.LandingFor`):
- No modules: `/no-modules`.
- One module: straight into it.
- Several: Home.

A requested page is honoured only if it passes `SafeReturnUrl`: a local path, and Home, a profile or admin page, or a module the user may open.

**Data scope** (`DataScope`, applied inside queries):
1. **Plant is the outer boundary:** only plants where the user holds the permission.
2. **No rules for the module:** everything in those plants, except where all of the user's roles there have `requires_data_scope` set (an operator). Then the user reaches nothing until rules are set.
3. **Rules:** different types combine with AND, values of one type with OR.
   - Core types: `plant`, `section`, `line`, `own`.
   - A module can add its own, such as `machine`, with an expression and `ScopeValuesAsync`.
4. **A rule the record cannot be checked against matches nothing**, so a mistake denies rather than leaks.
5. **Out-of-scope records answer 404**, and updates or deletes load through the same scoped query, so IDOR is closed in one place.

**Core permissions** (Administration):

| Key | Allows |
|---|---|
| `platform.users.manage` | Create users, deactivate them, reset passwords, grant roles |
| `platform.roles.manage` | Roles and their permissions |
| `platform.scopes.manage` | Users' data scope |
| `platform.modules.manage` | Modules: activate, name, order |
| `platform.sessions.manage` | See and end sessions |
| `platform.organisation.manage` | Plants, sections, lines |
| `platform.audit.view` | Audit log |

**Machine Monitoring:**
- Permissions: `monitoring.floor.view`, `monitoring.reports.view`, `monitoring.reports.export`, `monitoring.health.view`, `monitoring.layouts.manage`, `monitoring.machines.manage`.
- Scope types: `plant`, `line`, `machine`.

**Sample:**
- Permissions: `sample.requests.view`, `sample.requests.create`, `sample.requests.approve`.
- Scope types: `plant`, `line`, `own`.

**Escalation rules** (`AdminEndpoints`):
- A role can be granted only for plants where the granter manages users, and only if they hold all its permissions there.
- Global roles can be granted only by a Super Admin, and only a Super Admin edits system roles.
- A custom role may contain only permissions its editor holds.
- The last active Super Admin cannot be removed.
- All these actions are audited.

## 5. Sign-in and sessions

```
Login page ─GET /api/auth/antiforgery?purpose=sign-in──▶ anonymous anti-forgery token
           ─POST /api/auth/login {userName, password, returnUrl}  (anti-forgery header, rate-limited)
   │ UseFreshSessionOnSignIn: revokes the session cookie the browser sent (if any) and hides it from the handler
   │ user missing or inactive → same hashing work, audit, generic 401
   │ wrong password → failed count +1, lockout at 5 (15 min) → the same generic 401, audited
   │ ISecondFactor.IsRequiredAsync → {secondFactorRequired:true} (hook; none by default)
   ▼ success
SignIn → DbTicketStore.StoreAsync: new 256-bit key, SHA-256 hash and encrypted ticket stored,
         idle/absolute expiry from the user's roles (strictest set) or the defaults (30 min / 12 h)
Cookie __Host-pd.session = key (HttpOnly; Secure; SameSite=Strict; Path=/)
Response {redirect: safe return URL or landing}
   ▼
Each request: cookie → key → hash → session row → revoked? idle? absolute? user active? → slide idle (≤ every 30 s)
   → permission policy (perm:<key>) → module filter → validation filter → handler (+ data scope)
   ▼
Logout → row revoked. Password change → other rows revoked. Reset, deactivation, admin "end session(s)" → rows revoked.
```

- **Role changes** take effect on the next call, through the 60 s access cache, which is invalidated at once on the server that made the change. They need no new sign-in.
- **Why opaque sessions rather than JWT:** they can be revoked immediately, they need no signing keys or algorithm choices, and any service that can read the sessions table, or ask the core, can validate them (section 9).

## 6. Authorisation and validation in code

- **Fallback policy:** a signed-in user. Every API endpoint then declares `RequirePermission(…)` / `RequireAnyPermission(…)`. `EndpointCoverageTests` lists every route and fails on any route that has no permission and is not on two short, reviewed lists (anonymous: sign-in, logout, token, forgot-password, branding; signed-in-only: own profile, sessions, password, plant list).
- **`ValidationFilter`:** on every API group, it validates request objects against their data annotations. JSON with unknown fields is rejected.
- **Anti-forgery:** every non-GET `/api` call needs the header. Every 403 by a signed-in user is written to the audit log.

## 7. Web app

```
web/src/
  App.tsx                 routes: Home, /no-modules, /forbidden, /profile, /admin/* (lazy), /<module>/* (lazy)
  auth/Session.tsx        /api/portal/me: user, permissions per plant, modules, landing
  api/client.ts           401 → sign-in page (keeps the requested page); 403 on a page load → access-denied page
  components/AppShell.tsx header: logo, app name, active module, plant picker, launcher, account menu; ModuleTabs
  components/Launcher.tsx grid of permitted modules; keyboard (arrows, Escape), closes on outside click
  pages/                  Home (module cards + summary widgets), status pages, profile (password, own sessions), login
  pages/admin/            Users (roles per plant, data scope per module), Roles, Modules, Sessions, Organisation, Audit
  modules/registry.ts     key → lazy pages and an optional Home widget   ← the only shared file a module touches
  modules/monitoring/     Machine Monitoring pages
  modules/sample/         Sample pages
```

- **Code-splitting:** each module, and Administration, is its own chunk, loaded only when a permitted user opens it. The launcher list always comes from the server.
- **Responsive:**
  - Phones: compact header, full-width pop-ups, data tables become stacked cards.
  - Tablets: the editor panel moves under the list.
  - Large and wall displays (≥ 1800 px): more space and larger type.
- **Accessible:** visible focus, skip link, labelled controls.
- **Lint:** `web/lint` runs ESLint with security rules (unsafe DOM sinks, eval, `dangerouslySetInnerHTML`, ReDoS, hooks).

## 8. Uploads (shared core service)

`ISecureUploadService.SaveAsync(module, file, policy)` accepts a file only if all of these hold:
- the extension is allowed;
- the content matches it (PDF, PNG, JPEG, WEBP, XLSX, DOCX, CSV are checked by magic bytes or structure);
- the file is within the size limit;
- it carries no macros (`.xlsm`/`.docm`…, `vbaProject.bin`, or a macro content type);
- the `IFileScanner` hook does not report it infected.

Office files are also checked for:
- zip bombs (entry count, total size, compression ratio);
- XML DTDs (prohibited).

Files are stored under `Storage:Root` (outside the web root) with random names. Names are sanitised and kept in the database. Every accept and every rejection is audited.

Spreadsheets are read with `ISafeSpreadsheetReader`: cached values only, formulas are never evaluated.

Downloads go through `SafeFileResults.Attachment` after the module's permission and scope check. The response carries `Content-Disposition: attachment`, the exact content type, `nosniff`, `CSP: sandbox` and `no-store`. SVG, HTML and XML are not accepted kinds.

## 9. Hosting a module separately later (not built)

Only these things change:
1. **Reverse proxy:** IIS ARR, nginx or YARP sends `/api/<key>/*` and the module's assets to the module's service, and everything else to the core. One origin stays, so cookie, CSRF and CSP are unchanged.
2. **Cookie scope:** on one origin, `__Host-pd.session` with `Path=/` stays. With a sub-domain per module, use a `Domain=.<site>` cookie without the `__Host-` prefix, still Secure and SameSite=Strict, and share the Data Protection key ring.
3. **Central auth validation:** the module service references Contracts plus a small `Platform.Auth.Client`. That validates the cookie in one of two ways:
   - by reading `platform.sessions` (hash lookup) and the access tables through a read-only login;
   - by calling the core's `POST /internal/auth/introspect` on the private network (mTLS or a shared secret), cached for at most 30 s, so revocation arrives within that time.
   It builds the same `AccessProfile`, so `ICurrentAccess` and `DataScope` work unchanged.
4. **Least-privilege database login per module:** DML on its own schema; SELECT on the access tables; INSERT only on `audit_log`. Migrations run under the owner role (`docs/security.md`).
5. **Audit:** the module keeps `IAuditWriter`. The chain's advisory lock already serialises writers across processes.
6. **Module code** doesn't change: it uses only Contracts and its own `DbContext`.

## 10. Adding a new module

1. **Copy `src/PlantDigitalization.Modules.Sample`** to `src/PlantDigitalization.Modules.<Name>`. Keep the single project reference to `PlantDigitalization.Platform.Contracts`, and add the project to the solution.
2. **Edit the manifest** (`IPortalModule`):
   - key: lower case; it is also the API prefix, page prefix and schema;
   - name, description and icon (a name from `web/src/components/Icon.tsx`);
   - permissions (keys `<key>.<thing>.<verb>`);
   - scope types.
3. **Give records the scope interfaces** they support: `IPlantOwned`, and optionally `ILineOwned`, `ISectionOwned`, `IOwnedByUser`. Set the `DbContext`'s schema to the key.
4. **Create the first migration:**
   `dotnet ef migrations add Initial --project src/PlantDigitalization.Modules.<Name> --startup-project src/PlantDigitalization.Api --context <Name>DbContext --output-dir Data/Migrations`
5. **Write the endpoints** in `MapEndpoints`:
   - every endpoint has `RequirePermission(…)`;
   - every read, update and delete goes through `profile.ScopeFor(permission).Apply(query)`;
   - new records are checked with `Allows`;
   - approvals use `ApprovalGuard`, uploads use `ISecureUploadService`, and changes are written with `IAuditWriter`.
6. **Register it** in `src/PlantDigitalization.Api/Program.cs` with one line: `services.AddPortalModule(new <Name>Module(), config);`. Add a project reference.
7. **Web:** create `web/src/modules/<key>/index.tsx` (default export: the module's `<Routes>`) and an optional `HomeWidget.tsx`. Add one entry to `web/src/modules/registry.ts`.
8. **Run the tests:** `EndpointCoverageTests` checks every new endpoint for a declared permission, 401 and 403. Add the module's own scope and IDOR tests, modelled on `ScopeAndApprovalTests`.
9. **Deploy.** The module appears in Administration → Modules. Put its permissions into a role, grant the role (per plant), and set scopes if needed. The launcher shows it to exactly those users.

Nothing in sign-in, the launcher, the shell or the access-control code changes.

## 11. Decisions taken against the original brief

| # | Topic | Decision |
|---|---|---|
| C1 | Password hashing | Argon2id via `Konscious.Security.Cryptography.Argon2` 1.3.1 (MIT). PBKDF2 hashes are re-hashed at the next sign-in. |
| C2 | Roles in code | Moved to tables. `user_role_assignments` is kept until you approve dropping it. |
| C3 | Token type | Opaque server-side sessions, not JWT (section 5) |
| C4 | Wall displays and idle timeout | Timeouts per role (the strictest set applies). Give display-only roles long timeouts. |
| C5 | Password length | 12 minimum. Existing passwords keep working until they are next changed. |
| C6 | Forgot password | No e-mail on the server: a generic answer, an audit entry, and an administrator resets the password |
| C7 | `.xls` | Not accepted (cannot be parsed safely); `.xlsx` and `.csv` only |
| C8 | TypeScript lint | typescript-eslint does not support TypeScript 7 yet, so lint runs from `web/lint` with TypeScript 6; the app still builds with 7 |
| C9 | Machine Monitoring's operator machines | Became `machine` scope rules. The old `monitoring.user_machine_assignments` table is unused but kept. |

## 12. Delivery status

| Step | Status |
|---|---|
| 1. Security baseline: sessions, Argon2id, policy, validation, rate limits, headers, errors, deny-by-default, API test harness | Done |
| 2. Core data model and migration; Contracts | Done |
| 3. Module registry, launcher API; Machine Monitoring as a module; Sample module | Done |
| 4. Web shell, launcher, Home, status pages, admin screens, lazy modules, responsive | Done |
| 5. Shared upload service | Done |
| 6. Seed users, security checklist, README, `.env.example`, dependency scans, SAST | Done |

**Not built (hooks only):** MFA, e-mail password reset, antivirus scanning.

**Still to decide:**
- dropping `platform.user_role_assignments` and `monitoring.user_machine_assignments`;
- the external penetration test.
