using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlantDigitalization.Platform.Data.Migrations
{
    /// <inheritdoc />
    public partial class PortalCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "created_by",
                schema: "platform",
                table: "users",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "deactivated_utc",
                schema: "platform",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "password_changed_utc",
                schema: "platform",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "updated_by",
                schema: "platform",
                table: "users",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "updated_utc",
                schema: "platform",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "correlation_id",
                schema: "platform",
                table: "audit_log",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "module_key",
                schema: "platform",
                table: "audit_log",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "user_agent",
                schema: "platform",
                table: "audit_log",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "modules",
                schema: "platform",
                columns: table => new
                {
                    key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    display_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    icon = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    route = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    is_installed = table.Column<bool>(type: "boolean", nullable: false),
                    created_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_modules", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "permissions",
                schema: "platform",
                columns: table => new
                {
                    key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    module_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    is_retired = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permissions", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "roles",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    is_system = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    is_global = table.Column<bool>(type: "boolean", nullable: false),
                    requires_data_scope = table.Column<bool>(type: "boolean", nullable: false),
                    idle_timeout_minutes = table.Column<int>(type: "integer", nullable: true),
                    absolute_timeout_hours = table.Column<int>(type: "integer", nullable: true),
                    created_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_roles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "sessions",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_seen_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    idle_minutes = table.Column<int>(type: "integer", nullable: false),
                    idle_expires_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    absolute_expires_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    revoked_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    revoke_reason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ip_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    user_agent = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    ticket = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_sessions_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "platform",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stored_files",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    module_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    original_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    stored_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    content_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    scan_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    uploaded_by = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stored_files", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "user_data_scopes",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    module_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    scope_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    scope_value = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    created_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_data_scopes", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_data_scopes_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "platform",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "role_permissions",
                schema: "platform",
                columns: table => new
                {
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    permission_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_role_permissions", x => new { x.role_id, x.permission_key });
                    table.ForeignKey(
                        name: "fk_role_permissions_portal_roles_role_id",
                        column: x => x.role_id,
                        principalSchema: "platform",
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_roles",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_roles", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_roles_plants_plant_id",
                        column: x => x.plant_id,
                        principalSchema: "platform",
                        principalTable: "plants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_user_roles_roles_role_id",
                        column: x => x.role_id,
                        principalSchema: "platform",
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_user_roles_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "platform",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_module_key",
                schema: "platform",
                table: "audit_log",
                column: "module_key");

            migrationBuilder.CreateIndex(
                name: "ix_permissions_module_key",
                schema: "platform",
                table: "permissions",
                column: "module_key");

            migrationBuilder.CreateIndex(
                name: "ix_roles_key",
                schema: "platform",
                table: "roles",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sessions_token_hash",
                schema: "platform",
                table: "sessions",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sessions_user_id_revoked_utc",
                schema: "platform",
                table: "sessions",
                columns: new[] { "user_id", "revoked_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_stored_files_module_key",
                schema: "platform",
                table: "stored_files",
                column: "module_key");

            migrationBuilder.CreateIndex(
                name: "ix_user_data_scopes_user_id_module_key_scope_type_scope_value",
                schema: "platform",
                table: "user_data_scopes",
                columns: new[] { "user_id", "module_key", "scope_type", "scope_value" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_roles_plant_id",
                schema: "platform",
                table: "user_roles",
                column: "plant_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_roles_role_id",
                schema: "platform",
                table: "user_roles",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_roles_user_id_role_id_plant_id",
                schema: "platform",
                table: "user_roles",
                columns: new[] { "user_id", "role_id", "plant_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            // ---- data: the four roles that used to be defined in code become system roles with fixed ids,
            // existing grants move to user_roles, and operators' machine assignments become data-scope rules.
            // Nothing is deleted: user_role_assignments and monitoring.user_machine_assignments stay as they were.
            migrationBuilder.Sql("""
                INSERT INTO platform.roles (id, key, name, description, is_system, is_active, is_global, requires_data_scope, created_utc, updated_utc) VALUES
                  ('0193a000-0000-7000-8000-000000000001', 'super-admin', 'Super Admin', 'Full access to every plant, module and setting.', true, true, true, false, now(), now()),
                  ('0193a000-0000-7000-8000-000000000002', 'plant-admin', 'Plant Admin', 'Manages users, scopes, organisation and Machine Monitoring for one plant.', true, true, false, false, now(), now()),
                  ('0193a000-0000-7000-8000-000000000003', 'supervisor', 'Supervisor', 'Monitors the plant and works with reports.', true, true, false, false, now(), now()),
                  ('0193a000-0000-7000-8000-000000000004', 'operator', 'Operator', 'Sees the live status of the machines in their data scope.', true, true, false, true, now(), now())
                ON CONFLICT (key) DO NOTHING;

                INSERT INTO platform.role_permissions (role_id, permission_key)
                SELECT '0193a000-0000-7000-8000-000000000002'::uuid, p FROM unnest(ARRAY[
                  'platform.users.manage', 'platform.scopes.manage', 'platform.sessions.manage', 'platform.organisation.manage', 'platform.audit.view',
                  'monitoring.floor.view', 'monitoring.reports.view', 'monitoring.reports.export', 'monitoring.health.view',
                  'monitoring.layouts.manage', 'monitoring.machines.manage']) AS p
                UNION ALL
                SELECT '0193a000-0000-7000-8000-000000000003'::uuid, p FROM unnest(ARRAY[
                  'monitoring.floor.view', 'monitoring.reports.view', 'monitoring.reports.export', 'monitoring.health.view']) AS p
                UNION ALL
                SELECT '0193a000-0000-7000-8000-000000000004'::uuid, 'monitoring.floor.view'
                ON CONFLICT DO NOTHING;

                INSERT INTO platform.user_roles (id, user_id, role_id, plant_id, created_utc, created_by)
                SELECT gen_random_uuid(), a.user_id, r.id, CASE WHEN r.is_global THEN NULL ELSE a.plant_id END, a.created_utc, a.created_by
                FROM platform.user_role_assignments a JOIN platform.roles r ON r.key = a.role_key
                ON CONFLICT DO NOTHING;

                UPDATE platform.users SET password_changed_utc = created_utc WHERE password_changed_utc IS NULL;

                -- Only for users who hold nothing but the operator role: anyone else saw whole plants before,
                -- and a machine rule would now narrow what they see.
                DO $$
                BEGIN
                  IF to_regclass('monitoring.user_machine_assignments') IS NOT NULL THEN
                    INSERT INTO platform.user_data_scopes (id, user_id, module_key, scope_type, scope_value, created_utc)
                    SELECT gen_random_uuid(), m.user_id, 'monitoring', 'machine', m.machine_id::text, now()
                    FROM monitoring.user_machine_assignments m
                    WHERE NOT EXISTS (SELECT 1 FROM platform.user_role_assignments a WHERE a.user_id = m.user_id AND a.role_key <> 'operator')
                    ON CONFLICT DO NOTHING;
                  END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "modules",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "permissions",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "role_permissions",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "sessions",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "stored_files",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "user_data_scopes",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "user_roles",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "roles",
                schema: "platform");

            migrationBuilder.DropIndex(
                name: "ix_audit_log_module_key",
                schema: "platform",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "created_by",
                schema: "platform",
                table: "users");

            migrationBuilder.DropColumn(
                name: "deactivated_utc",
                schema: "platform",
                table: "users");

            migrationBuilder.DropColumn(
                name: "password_changed_utc",
                schema: "platform",
                table: "users");

            migrationBuilder.DropColumn(
                name: "updated_by",
                schema: "platform",
                table: "users");

            migrationBuilder.DropColumn(
                name: "updated_utc",
                schema: "platform",
                table: "users");

            migrationBuilder.DropColumn(
                name: "correlation_id",
                schema: "platform",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "module_key",
                schema: "platform",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "user_agent",
                schema: "platform",
                table: "audit_log");
        }
    }
}
