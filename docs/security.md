# Security notes

## Built in

* **Sign-in:** ASP.NET Core Identity with Argon2id hashes (older PBKDF2 hashes are re-hashed at the
  next sign-in), a minimum of 12 characters with no composition rules (NIST SP 800-63B / ASVS 2.1),
  a common-password check, and lockout for 15 minutes after 5 failures. One message for every failed
  sign-in. Admin-set passwords must be changed at first sign-in, and the server refuses every
  protected endpoint until they are.
* **Session:** server-side sessions. The `__Host-` cookie (HttpOnly, Secure, SameSite=Strict) holds only a random key;
  the database holds its hash, the idle and absolute expiry (configurable per role) and the device.
  Logout, password change, reset and deactivation end sessions at once. Every sign-in gets a new key.
  Anti-forgery tokens are required on every state-changing API call.
* **Authorisation:** permissions declared by each module, bundled into roles held per plant, and
  narrowed by data scope inside queries. They are checked on the server for every request and every live update.
  Every API route must declare a permission; a test fails otherwise.
* **Audit:** an append-only `platform.audit_log`, chained with SHA-256. A database trigger blocks
  UPDATE, DELETE and TRUNCATE. Super Admins can verify the chain from the Audit page.
* **Headers:** a strict Content-Security-Policy (no inline scripts), X-Frame-Options DENY, nosniff,
  no-referrer, and HSTS outside development.
* **Secrets:** none in configuration files. DPAPI-protected file in production, user secrets in development.
* **Exports:** CSV cells starting with `= + - @` are neutralised against formula injection.

## Production database roles

Run as `plantdig_owner` after the first migration. Repeat the schema lines for every module schema
(`monitoring` and, when switched on, `sample`; each new module adds its own).

```sql
CREATE ROLE plantdig_app LOGIN PASSWORD '...';
GRANT CONNECT ON DATABASE plant_digitalization TO plantdig_app;
GRANT USAGE ON SCHEMA platform, monitoring TO plantdig_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA platform, monitoring TO plantdig_app;
GRANT USAGE ON ALL SEQUENCES IN SCHEMA platform, monitoring TO plantdig_app;
-- The audit log is insert-and-read only for the application.
REVOKE UPDATE, DELETE, TRUNCATE ON platform.audit_log FROM plantdig_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA platform, monitoring GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO plantdig_app;
```

Set `Database:MigrateOnStartup` to `false` and apply migrations as `plantdig_owner`, so the
application login cannot alter the schema or drop the audit trigger. Module registration (rows in
`platform.modules` and `platform.permissions`) is data, not schema, and works with these grants.

When a module is later hosted on its own, give it its own login. That login gets full DML on its own schema,
read access to the access tables (`sessions`, `users`, `user_roles`, `roles`, `role_permissions`,
`user_data_scopes`, `permissions`, `modules`, `plants`, `sections`, `lines`), and INSERT on `audit_log` only.
See `docs/architecture.md` §9.

The full list of security controls and where each is implemented is in `docs/security-checklist.md`.

## Still to do before go-live

* Move controllers to **MQTT over TLS (8883)** with per-device credentials, and close 1883 to everything but the machine network.
* Rotate the passwords that sat in the original Machine Monitor's `appsettings.json`: the broker account, the MongoDB user and the seed admin.
* Commission an external penetration test, and keep the SBOM (`dotnet list package --include-transitive`, `npm ls`) with each release.
