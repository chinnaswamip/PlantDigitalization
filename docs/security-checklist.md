# Security checklist (OWASP Top 10 / ASVS Level 2)

Each item of the portal brief, where it is implemented, how it is proved, and its status.

**Status:**
- **Done:** built and covered by a test or a build check.
- **Deploy:** must be set on the server; the steps are in `docs/deployment.md` and `docs/security.md`.
- **Hook:** the extension point exists; the feature itself is not built.

Paths are relative to the repository root. Tests are in `tests/PlantDigitalization.Tests`.

## Authentication and session

| Item | Where | Proof | Status |
|---|---|---|---|
| Argon2id password hashing (19 MiB, t=2, p=1); old PBKDF2 hashes re-hashed at next sign-in | `src/PlantDigitalization.Platform/Security/Passwords.cs` `Argon2PasswordHasher`; registered in `Api/Program.cs` | `PasswordTests` (hash, wrong password, legacy rehash, malformed hashes) | Done |
| Password policy: ≥ 12 characters, ≤ 128, no composition rules, common-password and user-name checks | `Passwords.cs` `PasswordPolicyValidator` + `Security/common-passwords.txt`; Identity options in `Program.cs` | `PasswordTests`, `Weak_passwords_are_refused` | Done |
| Passwords never in logs, URLs or responses | Bodies only (POST JSON); the audit log stores reasons, never values; Serilog logs path and status only | `Failed_sign_ins_look_the_same_and_lead_to_lockout` checks the audit log for the password | Done |
| Lockout after repeated failures (5 → 15 min, configurable) | Identity lockout in `Program.cs`; `AuthEndpoints.LoginAsync` (`CheckPasswordSignInAsync` with lockout) | `Failed_sign_ins_look_the_same_and_lead_to_lockout` | Done |
| No user enumeration: one message for unknown user, wrong password and locked account; same work done for unknown users; forgot-password answers the same either way | `AuthEndpoints.SignInFailedMessage`, `DummyHash`, `/api/auth/forgot-password` | `Failed_sign_ins_look_the_same…` | Done |
| Rate limits: sign-in, password reset/change, and every API call | `Program.cs` `AddRateLimiter` (policies `login`, `sensitive`, global limiter per user/IP) | Configured; limits raised in the test fixture | Done |
| Session cookie HttpOnly, Secure, SameSite=Strict, host-only (`__Host-`), Path=/ | `Security/SessionStore.cs` `SessionService.Configure`; `Auth:CookieName` | `Session_cookie_is_host_only_httponly_secure_and_strict` | Done |
| Server-side sessions; only a SHA-256 hash of the 256-bit key is stored; device and IP recorded | `SessionStore.cs` `DbTicketStore`; table `platform.sessions` | `Logout_invalidates_the_session_on_the_server` | Done |
| Idle and absolute timeouts, configurable per role (strictest applies) | `DbTicketStore.RetrieveAsync`, `AccessService.SessionLimitsAsync`, `roles.idle_timeout_minutes` / `absolute_timeout_hours` | `Idle_session_expires_on_the_server`, `Role_timeouts_apply_the_strictest_value` | Done |
| Logout invalidates on the server | `/api/auth/logout` → `DbTicketStore.RemoveAsync` | `Logout_invalidates_the_session_on_the_server` | Done |
| Revocation on password change (other sessions), password reset, deactivation, admin action | `AuthEndpoints` change-password; `AdminEndpoints` reset-password / save user / revoke; `SessionService.RevokeAllAsync` | `Changing_the_password_ends_other_sessions`, `Deactivating_a_user_ends_their_sessions` | Done |
| New session id at every sign-in (no fixation); the old session is revoked | `SessionService.UseFreshSessionOnSignIn` (before authentication) | `Sign_in_issues_a_new_session_id` | Done |
| Post-login redirect validated against an allow-list (local path, permitted module, Home or admin) | `Portal/PortalService.SafeReturnUrl`, used by `/api/auth/login` | `LandingTests.Return_url_must_be_local_and_permitted`, `Open_redirect_is_refused…` | Done |
| MFA can be added later | `Portal/RequestServices.cs` `ISecondFactor` (default `NoSecondFactor`), called in `AuthEndpoints.LoginAsync` before a session is issued | n/a | Hook |
| Tokens (JWT) | Not used: opaque server-side sessions instead (see `docs/architecture.md` §5), so signing-algorithm and refresh-token rules do not apply | n/a | n/a |

## Authorisation

| Item | Where | Proof | Status |
|---|---|---|---|
| Server-side check on every API route; the fallback policy requires a signed-in user | `Program.cs` `SetFallbackPolicy`; `RequirePermission` / `RequireAnyPermission` in `Platform.Contracts/Endpoints.cs`; `Security/PermissionAuthorization.cs` | `EndpointCoverageTests` | Done |
| Deny by default: a route without a permission fails a test | `EndpointCoverageTests.Every_api_endpoint_declares_a_permission_or_is_on_the_reviewed_list` (short reviewed lists of anonymous and signed-in-only routes) | the test itself | Done |
| Unauthenticated → 401 and unauthorised → 403 for every protected endpoint | All endpoints found by routing | `Every_protected_endpoint_answers_401…`, `Every_permission_endpoint_answers_403…`, `Module_endpoints_answer_403…` | Done |
| Permitted user gets through (no 401/403/5xx) on every read endpoint | | `A_permitted_user_is_let_through_every_read_endpoint…` | Done |
| Module access computed on the server (active module and at least one of its permissions); inactive module closes its API | `AccessService.LivePermissionsAsync`, `PortalService.ModulesFor`; group filter in `Api/Startup/PortalModules.cs` | `Deactivating_a_module_closes_its_api…`, `PermissionResolutionTests` | Done |
| Data scope applied inside queries; out-of-scope records answer 404 (IDOR) | `Platform.Contracts/DataScope.cs` `Apply` / `Allows`; used by modules (e.g. `Modules.Sample/SampleModule.cs`, `MachineAccessService`) | `DataScopeTests`, `Records_outside_the_users_plant_are_not_found`, `Changing_the_id_does_not_reach_someone_elses_record`, `Own_scope_shows_only_the_users_records`, `Operator_sees_only_the_machines_in_their_scope` | Done |
| No self-approval; every status change audited | `Platform.Contracts/Audit.cs` `ApprovalGuard`; used in the Sample module | `ApprovalGuardTests`, `Nobody_approves_their_own_submission_and_decisions_are_audited` | Done |
| Admin actions permission-checked and audited; no privilege escalation (grant only what you hold; global roles by Super Admin only; last Super Admin protected) | `Api/Endpoints/AdminEndpoints.cs` (`SaveRoleAsync`, `SaveUserAsync`, `CanManageAsync`) | `Plant_admin_cannot_escalate`, `Admin_changes_to_roles_and_scopes_are_audited` | Done |
| Module boundaries: modules reference only `Platform.Contracts` | project references | `ModuleBoundaryTests` | Done |

## Input and output

| Item | Where | Proof | Status |
|---|---|---|---|
| Parameterised queries / ORM only | EF Core everywhere. The two identifier-only statements (`LISTEN`, test `CREATE DATABASE`) are validated and documented. The .NET security analyzers (CA2100 etc.) run on every build. | `Directory.Build.props` `AnalysisModeSecurity=All` | Done |
| Server-side schema validation; unexpected fields rejected | `ValidationFilter` (data annotations) on every API group; `JsonUnmappedMemberHandling.Disallow` in `Program.cs` | `Invalid_input_is_rejected_by_the_server`, `Unexpected_json_fields_are_rejected` | Done |
| Output encoding; no raw HTML from data | React escapes all output; ESLint forbids `dangerouslySetInnerHTML` and unsafe DOM sinks (`web/lint/eslint.config.js`); strict CSP | `npm run lint` | Done |
| CSRF protection on cookie-authenticated state changes | `Api/Startup/SecurityMiddleware.UseApiAntiforgery` (every non-GET `/api` call); SameSite=Strict cookies; sign-in uses an anonymous token | `State_changes_without_the_anti_forgery_token_are_rejected` | Done |

## File uploads

These are shared core services that every module uses (`ISecureUploadService`).

| Item | Where | Proof | Status |
|---|---|---|---|
| Extension allow-list and magic-byte check | `Platform/Files/SecureUploads.cs` `FileInspector.Verify` | `FileInspectionTests.Spoofed_extension_is_refused`, `UploadTests` | Done |
| Macro-enabled files rejected (by extension, `vbaProject.bin`, or macro content type) | `FileInspector.VerifyOfficeZip`, `MacroExtensions` | `Macro_enabled_workbook_is_refused…`, `UploadTests` | Done |
| Size and count limits | `UploadPolicy.MaxBytes`, read stops at the limit; one file per request; `Kestrel:Limits:MaxRequestBodySize` | `UploadTests` (6 MB refused at 5 MB) | Done |
| Sanitised names; random stored names outside the web root; not executable | `FileInspector.SanitizeFileName`; `SecureUploadService` (`Storage:Root`, GUID names) | `File_names_are_sanitised` | Done (folder rights: Deploy) |
| Antivirus before a file is available | `IFileScanner` (default `NoFileScanner` records "not-scanned"; "infected" files are refused) | n/a | Hook |
| Spreadsheets: no formula evaluation, zip-bomb and XXE protection | `SafeSpreadsheetReader` (cached values only), `VerifyOfficeZip` (entry count, size, ratio, `DtdProcessing.Prohibit`) | `Zip_bomb_and_xxe_are_refused`, `Spreadsheet_reader_returns_cached_formula_values…` | Done |
| Formula injection in exports | `ReportExporter` neutralises `= + - @` cells (existing) | existing report tests | Done |
| Vector or markup files never served inline | SVG, HTML and XML are not accepted kinds; downloads carry `CSP: sandbox` | `Wrong_type_spoofed_extension…` | Done |
| Downloads only after permission and scope check, with the right Content-Type and `attachment` | `SafeFileResults.Attachment`; Sample module download endpoint | `A_valid_file_is_stored_and_served_only_as_an_attachment…` | Done |

## Headers and transport

| Item | Where | Proof | Status |
|---|---|---|---|
| HTTPS only, HSTS | `UseHsts` outside development; Secure cookies; HTTP → HTTPS redirect at IIS or the proxy | headers test | Done (redirect: Deploy) |
| CSP without unsafe-inline / unsafe-eval; frame-ancestors 'none' | `SecurityMiddleware.UseSecurityHeaders` | `Responses_carry_security_headers_and_no_banners` | Done |
| nosniff, X-Frame-Options DENY, Referrer-Policy, Permissions-Policy, COOP/CORP | `UseSecurityHeaders` | same | Done |
| Cache-Control: no-store on API and hub responses | `UseSecurityHeaders` | same | Done |
| CORS: no cross-origin access | No CORS policy is registered, so browsers refuse cross-origin reads, with or without credentials | n/a | Done |
| Unused HTTP methods disabled | Endpoints map explicit methods; other methods get 405/404, and non-GET calls without the anti-forgery header are refused | coverage tests | Done |
| No server or framework version banners | Kestrel `AddServerHeader=false`; `Server` and `X-Powered-By` removed; version no longer in `/api/branding`. On IIS also remove `X-Powered-By` in IIS (`docs/deployment.md`). | headers test | Done (IIS: Deploy) |

## Errors, logging and secrets

| Item | Where | Proof | Status |
|---|---|---|---|
| No stack traces or database errors to the client; generic error with correlation id | `UseExceptionHandler` + `AddProblemDetails` customisation (`correlationId`, no `exception`, no detail on 5xx); `X-Correlation-Id` header; `UseCorrelationId` adds it to every log line | `Errors_carry_a_correlation_id_and_no_internal_details` | Done |
| Security events logged (sign-in success/failure, lockout, access denied, role/permission/scope/module changes, uploads and rejections, approvals, session revocations) | `platform.audit_log` (append-only, hash-chained, with module, IP, user agent and correlation id) via `AuditService` / `IAuditWriter`; `UseAccessDeniedAudit` | several API tests read the audit log | Done |
| No passwords, tokens or unnecessary personal data in logs | Audit details hold names, ids and reasons only; session keys are never logged (only hashes stored) | lockout test | Done |
| Secrets from environment, user secrets or a DPAPI file; nothing committed; `.env.example` only | `Program.cs` configuration order; `.gitignore`; `.env.example` | review | Done |
| Least-privilege database user; no schema changes at runtime in production | `Database:MigrateOnStartup=false` and the grants in `docs/security.md` | n/a | Deploy |

## Dependencies and build

| Item | Where | Proof | Status |
|---|---|---|---|
| Pinned versions | NuGet: central exact versions (`Directory.Packages.props`). npm: exact versions in `web/package.json` and `web/lint/package.json`, with lock files. | review | Done |
| Vulnerability scan, high/critical fixed | NuGet audit on every restore, vulnerable packages fail the build (`Directory.Build.props`). `npm run audit` (web + lint). On 2026-12-08: 0 vulnerable NuGet packages; npm 2 high (react-router, ws) fixed → 0. | build, `npm run audit` | Done |
| Security lint / SAST | .NET analyzers with `AnalysisModeSecurity=All` (build has 0 warnings); ESLint with `eslint-plugin-security`, `no-unsanitized`, React hooks (`npm run lint`, 0 warnings) | build, lint | Done |

## Before go-live (outside the code)

- **TLS everywhere:**
  - HTTPS binding with HTTP → HTTPS redirect.
  - MQTT over TLS (8883) with a separate login for each device.
  - PostgreSQL with `SSL Mode=Require`.
- **IIS:**
  - Remove `X-Powered-By` and set request limits.
  - App pool identity gets Modify on `App_Data` and the storage folder only.
- **Database:**
  - Run migrations as the owner role.
  - The app role gets the grants in `docs/security.md`.
- **External penetration test.** Keep the SBOM (`dotnet list package --include-transitive`, `npm ls --all`) with each release.
- **Decide on MFA and antivirus**, then implement them behind the existing hooks.
