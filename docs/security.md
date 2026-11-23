# Security notes

## Built in

* **Sign-in:** ASP.NET Core Identity with salted PBKDF2 hashes, a minimum of 10 characters with no
  composition rules (NIST SP 800-63B), and lockout for 15 minutes after 5 failures. A login rate limit
  of 10 per minute per IP applies. Admin-set passwords must be changed at first sign-in, and the
  server refuses every protected endpoint until they are.
* **Session:** an HttpOnly, SameSite=Strict, Secure cookie with sliding expiry. Anti-forgery tokens
  are required on every state-changing API call.
* **Authorisation:** fine-grained permissions grouped into roles, held per plant. They are checked
  on the server for every request and every live update. Operators only receive assigned machines.
* **Audit:** an append-only `platform.audit_log`, chained with SHA-256. A database trigger blocks
  UPDATE, DELETE and TRUNCATE. Super Admins can verify the chain from the Audit page.
* **Headers:** a strict Content-Security-Policy (no inline scripts), X-Frame-Options DENY, nosniff,
  no-referrer, and HSTS outside development.
* **Secrets:** none in configuration files. DPAPI-protected file in production, user secrets in development.
* **Exports:** CSV cells starting with `= + - @` are neutralised against formula injection.

## Production database roles

Run as `plantdig_owner` after the first migration:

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
application login cannot alter the schema or drop the audit trigger.

## Still to do before go-live

* Move controllers to **MQTT over TLS (8883)** with per-device credentials, and close 1883 to everything but the machine network.
* Rotate the passwords that sat in the original Machine Monitor's `appsettings.json`: the broker account, the MongoDB user and the seed admin.
* Commission an external penetration test, and keep the SBOM (`dotnet list package --include-transitive`, `npm ls`) with each release.
