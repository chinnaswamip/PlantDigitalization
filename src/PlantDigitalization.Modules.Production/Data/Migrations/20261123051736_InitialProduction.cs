using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PlantDigitalization.Modules.Production.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialProduction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "production");

            migrationBuilder.CreateTable(
                name: "downtime_reasons",
                schema: "production",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    is_planned = table.Column<bool>(type: "boolean", nullable: false),
                    color = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_downtime_reasons", x => x.code);
                });

            migrationBuilder.CreateTable(
                name: "integration_runs",
                schema: "production",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    trigger = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    started_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    finished_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    items = table.Column<int>(type: "integer", nullable: false),
                    message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_integration_runs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "machine_profiles",
                schema: "production",
                columns: table => new
                {
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    process = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    model = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    signal_source = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    work_center = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    standard_cycle_seconds = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_machine_profiles", x => x.machine_id);
                    table.CheckConstraint("ck_machine_profiles_kind", "kind IN ('cnc', 'conventional')");
                });

            migrationBuilder.CreateTable(
                name: "production_counts",
                schema: "production",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    timestamp_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    good = table.Column<int>(type: "integer", nullable: false),
                    reject = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_production_counts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "production_orders",
                schema: "production",
                columns: table => new
                {
                    order_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    material = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    material_description = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    work_center = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: true),
                    planned_quantity = table.Column<int>(type: "integer", nullable: false),
                    unit = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    standard_cycle_seconds = table.Column<double>(type: "double precision", nullable: false),
                    planned_start_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    planned_end_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    actual_start_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    actual_end_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    confirmed_yield = table.Column<int>(type: "integer", nullable: false),
                    confirmed_scrap = table.Column<int>(type: "integer", nullable: false),
                    synced_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_production_orders", x => x.order_number);
                });

            migrationBuilder.CreateTable(
                name: "sap_confirmations",
                schema: "production",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    order_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    operation = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_center = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    from_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    to_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    yield = table.Column<int>(type: "integer", nullable: false),
                    scrap = table.Column<int>(type: "integer", nullable: false),
                    run_minutes = table.Column<double>(type: "double precision", nullable: false),
                    downtime_minutes = table.Column<double>(type: "double precision", nullable: false),
                    final_confirmation = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    sap_reference = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    created_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    posted_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sap_confirmations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "shifts",
                schema: "production",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    start_minute = table.Column<int>(type: "integer", nullable: false),
                    duration_minutes = table.Column<int>(type: "integer", nullable: false),
                    break_offset_minutes = table.Column<int>(type: "integer", nullable: false),
                    break_minutes = table.Column<int>(type: "integer", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shifts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "downtime_entries",
                schema: "production",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stop_start_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    reason_code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    comment = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    entered_by = table.Column<Guid>(type: "uuid", nullable: true),
                    entered_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    entered_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_downtime_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_downtime_entries_downtime_reasons_reason_code",
                        column: x => x.reason_code,
                        principalSchema: "production",
                        principalTable: "downtime_reasons",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_downtime_entries_machine_id_stop_start_utc",
                schema: "production",
                table: "downtime_entries",
                columns: new[] { "machine_id", "stop_start_utc" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_downtime_entries_reason_code",
                schema: "production",
                table: "downtime_entries",
                column: "reason_code");

            migrationBuilder.CreateIndex(
                name: "ix_integration_runs_started_utc",
                schema: "production",
                table: "integration_runs",
                column: "started_utc");

            migrationBuilder.CreateIndex(
                name: "ix_machine_profiles_work_center",
                schema: "production",
                table: "machine_profiles",
                column: "work_center");

            migrationBuilder.CreateIndex(
                name: "ix_production_counts_machine_id_timestamp_utc",
                schema: "production",
                table: "production_counts",
                columns: new[] { "machine_id", "timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_production_orders_machine_id_actual_start_utc",
                schema: "production",
                table: "production_orders",
                columns: new[] { "machine_id", "actual_start_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_production_orders_plant_id_status",
                schema: "production",
                table: "production_orders",
                columns: new[] { "plant_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_sap_confirmations_order_number_machine_id_from_utc",
                schema: "production",
                table: "sap_confirmations",
                columns: new[] { "order_number", "machine_id", "from_utc" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sap_confirmations_status",
                schema: "production",
                table: "sap_confirmations",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_shifts_plant_id_code",
                schema: "production",
                table: "shifts",
                columns: new[] { "plant_id", "code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "downtime_entries",
                schema: "production");

            migrationBuilder.DropTable(
                name: "integration_runs",
                schema: "production");

            migrationBuilder.DropTable(
                name: "machine_profiles",
                schema: "production");

            migrationBuilder.DropTable(
                name: "production_counts",
                schema: "production");

            migrationBuilder.DropTable(
                name: "production_orders",
                schema: "production");

            migrationBuilder.DropTable(
                name: "sap_confirmations",
                schema: "production");

            migrationBuilder.DropTable(
                name: "shifts",
                schema: "production");

            migrationBuilder.DropTable(
                name: "downtime_reasons",
                schema: "production");
        }
    }
}
