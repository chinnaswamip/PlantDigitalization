using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PlantDigitalization.Modules.Production.Data.Migrations
{
    /// <inheritdoc />
    public partial class CheckSheets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "check_templates",
                schema: "production",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    description = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    frequency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    interval_minutes = table.Column<int>(type: "integer", nullable: false),
                    grace_minutes = table.Column<int>(type: "integer", nullable: false),
                    processes = table.Column<List<string>>(type: "text[]", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_check_templates", x => x.id);
                    table.CheckConstraint("ck_check_templates_frequency", "frequency IN ('shift', 'interval')");
                });

            migrationBuilder.CreateTable(
                name: "check_entries",
                schema: "production",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    slot_key = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    shift_date = table.Column<DateOnly>(type: "date", nullable: false),
                    shift_code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    opens_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    due_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    submitted_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    failed_items = table.Column<int>(type: "integer", nullable: false),
                    order_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    remarks = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_check_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_check_entries_check_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "production",
                        principalTable: "check_templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "check_items",
                schema: "production",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    method = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    nominal = table.Column<double>(type: "double precision", nullable: true),
                    lower = table.Column<double>(type: "double precision", nullable: true),
                    upper = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_check_items", x => x.id);
                    table.CheckConstraint("ck_check_items_kind", "kind IN ('ok', 'number')");
                    table.ForeignKey(
                        name: "fk_check_items_check_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "production",
                        principalTable: "check_templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "check_results",
                schema: "production",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    entry_id = table.Column<long>(type: "bigint", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ok = table.Column<bool>(type: "boolean", nullable: false),
                    value = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_check_results", x => x.id);
                    table.ForeignKey(
                        name: "fk_check_results_check_entries_entry_id",
                        column: x => x.entry_id,
                        principalSchema: "production",
                        principalTable: "check_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_check_results_check_items_item_id",
                        column: x => x.item_id,
                        principalSchema: "production",
                        principalTable: "check_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_check_entries_plant_id_shift_date",
                schema: "production",
                table: "check_entries",
                columns: new[] { "plant_id", "shift_date" });

            migrationBuilder.CreateIndex(
                name: "ix_check_entries_template_id_machine_id_slot_key",
                schema: "production",
                table: "check_entries",
                columns: new[] { "template_id", "machine_id", "slot_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_check_items_template_id",
                schema: "production",
                table: "check_items",
                column: "template_id");

            migrationBuilder.CreateIndex(
                name: "ix_check_results_entry_id",
                schema: "production",
                table: "check_results",
                column: "entry_id");

            migrationBuilder.CreateIndex(
                name: "ix_check_results_item_id",
                schema: "production",
                table: "check_results",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_check_templates_plant_id_code",
                schema: "production",
                table: "check_templates",
                columns: new[] { "plant_id", "code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "check_results",
                schema: "production");

            migrationBuilder.DropTable(
                name: "check_entries",
                schema: "production");

            migrationBuilder.DropTable(
                name: "check_items",
                schema: "production");

            migrationBuilder.DropTable(
                name: "check_templates",
                schema: "production");
        }
    }
}
