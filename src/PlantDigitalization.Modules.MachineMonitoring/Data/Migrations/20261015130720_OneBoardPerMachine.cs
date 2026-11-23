using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlantDigitalization.Modules.MachineMonitoring.Data.Migrations
{
    /// <summary>
    /// A machine may stand on one board only. Where one was placed on several, it stays on the
    /// default board, else the first board in board order, and is taken off the others.
    /// </summary>
    public partial class OneBoardPerMachine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM monitoring.floor_layout_cells c
                USING (
                    SELECT c2.layout_id, c2.row, c2.column,
                           row_number() OVER (PARTITION BY c2.machine_id
                                              ORDER BY l.is_default DESC, l.sort_order, l.name, c2.row, c2.column) AS rank
                    FROM monitoring.floor_layout_cells c2
                    JOIN monitoring.floor_layouts l ON l.id = c2.layout_id
                    WHERE c2.machine_id IS NOT NULL
                ) d
                WHERE d.rank > 1 AND c.layout_id = d.layout_id AND c.row = d.row AND c.column = d.column;
                """);

            migrationBuilder.DropIndex(
                name: "ix_floor_layout_cells_machine_id",
                schema: "monitoring",
                table: "floor_layout_cells");

            migrationBuilder.CreateIndex(
                name: "ix_floor_layout_cells_machine_id",
                schema: "monitoring",
                table: "floor_layout_cells",
                column: "machine_id",
                unique: true,
                filter: "machine_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_floor_layout_cells_machine_id",
                schema: "monitoring",
                table: "floor_layout_cells");

            migrationBuilder.CreateIndex(
                name: "ix_floor_layout_cells_machine_id",
                schema: "monitoring",
                table: "floor_layout_cells",
                column: "machine_id");
        }
    }
}
