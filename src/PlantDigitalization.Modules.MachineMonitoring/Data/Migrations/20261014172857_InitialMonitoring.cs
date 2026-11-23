using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PlantDigitalization.Modules.MachineMonitoring.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialMonitoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "monitoring");

            migrationBuilder.CreateTable(
                name: "floor_layouts",
                schema: "monitoring",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    rows = table.Column<int>(type: "integer", nullable: false),
                    columns = table.Column<int>(type: "integer", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_floor_layouts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "machines",
                schema: "monitoring",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    machine_number = table.Column<int>(type: "integer", nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    light_type = table.Column<int>(type: "integer", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    red_topic = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    yellow_topic = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    green_topic = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    heartbeat_topic = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    created_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_machines", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "floor_layout_cells",
                schema: "monitoring",
                columns: table => new
                {
                    layout_id = table.Column<Guid>(type: "uuid", nullable: false),
                    row = table.Column<int>(type: "integer", nullable: false),
                    column = table.Column<int>(type: "integer", nullable: false),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: true),
                    label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_floor_layout_cells", x => new { x.layout_id, x.row, x.column });
                    table.ForeignKey(
                        name: "fk_floor_layout_cells_floor_layouts_layout_id",
                        column: x => x.layout_id,
                        principalSchema: "monitoring",
                        principalTable: "floor_layouts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_floor_layout_cells_machines_machine_id",
                        column: x => x.machine_id,
                        principalSchema: "monitoring",
                        principalTable: "machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "machine_connectivity_events",
                schema: "monitoring",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_online = table.Column<bool>(type: "boolean", nullable: false),
                    timestamp_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_seen_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_machine_connectivity_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_machine_connectivity_events_machines_machine_id",
                        column: x => x.machine_id,
                        principalSchema: "monitoring",
                        principalTable: "machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "machine_current_state",
                schema: "monitoring",
                columns: table => new
                {
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    red_is_on = table.Column<bool>(type: "boolean", nullable: false),
                    red_is_blinking = table.Column<bool>(type: "boolean", nullable: false),
                    red_is_offline_cached = table.Column<bool>(type: "boolean", nullable: false),
                    red_last_toggle_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    red_last_message_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    red_recent_toggle_count = table.Column<int>(type: "integer", nullable: false),
                    yellow_is_on = table.Column<bool>(type: "boolean", nullable: false),
                    yellow_is_blinking = table.Column<bool>(type: "boolean", nullable: false),
                    yellow_is_offline_cached = table.Column<bool>(type: "boolean", nullable: false),
                    yellow_last_toggle_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    yellow_last_message_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    yellow_recent_toggle_count = table.Column<int>(type: "integer", nullable: false),
                    green_is_on = table.Column<bool>(type: "boolean", nullable: false),
                    green_is_blinking = table.Column<bool>(type: "boolean", nullable: false),
                    green_is_offline_cached = table.Column<bool>(type: "boolean", nullable: false),
                    green_last_toggle_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    green_last_message_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    green_recent_toggle_count = table.Column<int>(type: "integer", nullable: false),
                    last_heartbeat_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    uptime_seconds = table.Column<long>(type: "bigint", nullable: true),
                    wifi_rssi = table.Column<int>(type: "integer", nullable: true),
                    firmware = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ip_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    is_offline = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status_since_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_machine_current_state", x => x.machine_id);
                    table.ForeignKey(
                        name: "fk_machine_current_state_machines_machine_id",
                        column: x => x.machine_id,
                        principalSchema: "monitoring",
                        principalTable: "machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "machine_heartbeats",
                schema: "monitoring",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    timestamp_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    uptime_seconds = table.Column<long>(type: "bigint", nullable: true),
                    wifi_rssi = table.Column<int>(type: "integer", nullable: true),
                    firmware = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ip_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    red_on = table.Column<bool>(type: "boolean", nullable: true),
                    yellow_on = table.Column<bool>(type: "boolean", nullable: true),
                    green_on = table.Column<bool>(type: "boolean", nullable: true),
                    red_blinking = table.Column<bool>(type: "boolean", nullable: true),
                    yellow_blinking = table.Column<bool>(type: "boolean", nullable: true),
                    green_blinking = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_machine_heartbeats", x => x.id);
                    table.ForeignKey(
                        name: "fk_machine_heartbeats_machines_machine_id",
                        column: x => x.machine_id,
                        principalSchema: "monitoring",
                        principalTable: "machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "machine_status_events",
                schema: "monitoring",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    light_color = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    is_on = table.Column<bool>(type: "boolean", nullable: false),
                    timestamp_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_machine_status_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_machine_status_events_machines_machine_id",
                        column: x => x.machine_id,
                        principalSchema: "monitoring",
                        principalTable: "machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_machine_assignments",
                schema: "monitoring",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_machine_assignments", x => new { x.user_id, x.machine_id });
                    table.ForeignKey(
                        name: "fk_user_machine_assignments_machines_machine_id",
                        column: x => x.machine_id,
                        principalSchema: "monitoring",
                        principalTable: "machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_floor_layout_cells_machine_id",
                schema: "monitoring",
                table: "floor_layout_cells",
                column: "machine_id");

            migrationBuilder.CreateIndex(
                name: "ix_floor_layouts_plant_id_name",
                schema: "monitoring",
                table: "floor_layouts",
                columns: new[] { "plant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_machine_connectivity_events_machine_id_timestamp_utc",
                schema: "monitoring",
                table: "machine_connectivity_events",
                columns: new[] { "machine_id", "timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_machine_heartbeats_machine_id_timestamp_utc",
                schema: "monitoring",
                table: "machine_heartbeats",
                columns: new[] { "machine_id", "timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_machine_heartbeats_timestamp_utc",
                schema: "monitoring",
                table: "machine_heartbeats",
                column: "timestamp_utc");

            migrationBuilder.CreateIndex(
                name: "ix_machine_status_events_machine_id_timestamp_utc",
                schema: "monitoring",
                table: "machine_status_events",
                columns: new[] { "machine_id", "timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_machines_line_id",
                schema: "monitoring",
                table: "machines",
                column: "line_id");

            migrationBuilder.CreateIndex(
                name: "ix_machines_plant_id_machine_number",
                schema: "monitoring",
                table: "machines",
                columns: new[] { "plant_id", "machine_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_machine_assignments_machine_id",
                schema: "monitoring",
                table: "user_machine_assignments",
                column: "machine_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "floor_layout_cells",
                schema: "monitoring");

            migrationBuilder.DropTable(
                name: "machine_connectivity_events",
                schema: "monitoring");

            migrationBuilder.DropTable(
                name: "machine_current_state",
                schema: "monitoring");

            migrationBuilder.DropTable(
                name: "machine_heartbeats",
                schema: "monitoring");

            migrationBuilder.DropTable(
                name: "machine_status_events",
                schema: "monitoring");

            migrationBuilder.DropTable(
                name: "user_machine_assignments",
                schema: "monitoring");

            migrationBuilder.DropTable(
                name: "floor_layouts",
                schema: "monitoring");

            migrationBuilder.DropTable(
                name: "machines",
                schema: "monitoring");
        }
    }
}
