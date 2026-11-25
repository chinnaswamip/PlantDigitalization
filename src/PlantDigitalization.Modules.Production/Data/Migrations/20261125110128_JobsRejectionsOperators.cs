using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PlantDigitalization.Modules.Production.Data.Migrations
{
    /// <inheritdoc />
    public partial class JobsRejectionsOperators : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "rejection_id",
                schema: "production",
                table: "production_counts",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "machine_components",
                schema: "production",
                columns: table => new
                {
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    material = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    description = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    cycle_seconds = table.Column<double>(type: "double precision", nullable: false),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_machine_components", x => new { x.machine_id, x.material });
                    table.CheckConstraint("ck_machine_components_cycle", "cycle_seconds > 0");
                });

            migrationBuilder.CreateTable(
                name: "operator_shifts",
                schema: "production",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shift_date = table.Column<DateOnly>(type: "date", nullable: false),
                    shift_code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    operator_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    signed_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_operator_shifts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "reject_reasons",
                schema: "production",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reject_reasons", x => x.code);
                });

            migrationBuilder.CreateTable(
                name: "rejections",
                schema: "production",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    material = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    shift_date = table.Column<DateOnly>(type: "date", nullable: false),
                    shift_code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    attributed_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    reason_code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    disposition = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    remarks = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    entered_by = table.Column<Guid>(type: "uuid", nullable: true),
                    entered_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    entered_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rejections", x => x.id);
                    table.CheckConstraint("ck_rejections_disposition", "disposition IN ('scrap', 'rework')");
                    table.CheckConstraint("ck_rejections_quantity", "quantity > 0");
                    table.ForeignKey(
                        name: "fk_rejections_reject_reasons_reason_code",
                        column: x => x.reason_code,
                        principalSchema: "production",
                        principalTable: "reject_reasons",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_production_counts_rejection_id",
                schema: "production",
                table: "production_counts",
                column: "rejection_id",
                unique: true,
                filter: "rejection_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_operator_shifts_machine_id_signed_on_utc",
                schema: "production",
                table: "operator_shifts",
                columns: new[] { "machine_id", "signed_on_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_operator_shifts_plant_id_shift_date",
                schema: "production",
                table: "operator_shifts",
                columns: new[] { "plant_id", "shift_date" });

            migrationBuilder.CreateIndex(
                name: "ix_rejections_machine_id_attributed_utc",
                schema: "production",
                table: "rejections",
                columns: new[] { "machine_id", "attributed_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_rejections_plant_id_shift_date",
                schema: "production",
                table: "rejections",
                columns: new[] { "plant_id", "shift_date" });

            migrationBuilder.CreateIndex(
                name: "ix_rejections_reason_code",
                schema: "production",
                table: "rejections",
                column: "reason_code");

            migrationBuilder.AddForeignKey(
                name: "fk_production_counts_rejections_rejection_id",
                schema: "production",
                table: "production_counts",
                column: "rejection_id",
                principalSchema: "production",
                principalTable: "rejections",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_production_counts_rejections_rejection_id",
                schema: "production",
                table: "production_counts");

            migrationBuilder.DropTable(
                name: "machine_components",
                schema: "production");

            migrationBuilder.DropTable(
                name: "operator_shifts",
                schema: "production");

            migrationBuilder.DropTable(
                name: "rejections",
                schema: "production");

            migrationBuilder.DropTable(
                name: "reject_reasons",
                schema: "production");

            migrationBuilder.DropIndex(
                name: "ix_production_counts_rejection_id",
                schema: "production",
                table: "production_counts");

            migrationBuilder.DropColumn(
                name: "rejection_id",
                schema: "production",
                table: "production_counts");
        }
    }
}
