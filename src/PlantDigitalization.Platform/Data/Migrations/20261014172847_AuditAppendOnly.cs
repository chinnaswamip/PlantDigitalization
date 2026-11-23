using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlantDigitalization.Platform.Data.Migrations
{
    /// <summary>
    /// Makes the audit log append-only at database level: any UPDATE, DELETE or
    /// TRUNCATE raises an error, whatever the application does. In production the
    /// schema owner should be a separate account from the application's login, so
    /// the application cannot drop this trigger either (see docs/security.md).
    /// </summary>
    public partial class AuditAppendOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION platform.audit_log_append_only() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'audit_log is append-only (% blocked)', TG_OP;
                END;
                $$;

                CREATE TRIGGER audit_log_no_update_delete
                    BEFORE UPDATE OR DELETE ON platform.audit_log
                    FOR EACH ROW EXECUTE FUNCTION platform.audit_log_append_only();

                CREATE TRIGGER audit_log_no_truncate
                    BEFORE TRUNCATE ON platform.audit_log
                    FOR EACH STATEMENT EXECUTE FUNCTION platform.audit_log_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS audit_log_no_truncate ON platform.audit_log;
                DROP TRIGGER IF EXISTS audit_log_no_update_delete ON platform.audit_log;
                DROP FUNCTION IF EXISTS platform.audit_log_append_only();
                """);
        }
    }
}
