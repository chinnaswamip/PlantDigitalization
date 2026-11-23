using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlantDigitalization.Modules.MachineMonitoring.Data.Migrations
{
    /// <summary>
    /// Replaces the fixed red/yellow/green topics and lamp count with a set-up per lamp:
    /// colour, meaning and topic. Existing machines are converted the way
    /// MachineLampDefaults.FromLegacy converts imported ones: a 2-lamp tower becomes red
    /// for stopped and amber for running (on the old green topic); a 3-lamp tower becomes
    /// red, amber and green for stopped, warning and running.
    /// </summary>
    public partial class ConfigurableLamps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "machine_lamps",
                schema: "monitoring",
                columns: table => new
                {
                    machine_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    color = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    signal = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    topic = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_machine_lamps", x => new { x.machine_id, x.position });
                    table.CheckConstraint("ck_machine_lamps_color", "color IN ('red', 'amber', 'yellow', 'green', 'blue', 'white')");
                    table.CheckConstraint("ck_machine_lamps_position", "position BETWEEN 1 AND 3");
                    table.CheckConstraint("ck_machine_lamps_signal", "signal IN ('running', 'warning', 'stopped')");
                    table.ForeignKey(
                        name: "fk_machine_lamps_machines_machine_id",
                        column: x => x.machine_id,
                        principalSchema: "monitoring",
                        principalTable: "machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_machine_lamps_machine_id_signal",
                schema: "monitoring",
                table: "machine_lamps",
                columns: new[] { "machine_id", "signal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_machine_lamps_topic",
                schema: "monitoring",
                table: "machine_lamps",
                column: "topic");

            // A missing green topic was "{prefix}/lamp3/status" in the original system.
            migrationBuilder.Sql("""
                INSERT INTO monitoring.machine_lamps (machine_id, position, color, signal, topic)
                SELECT id, row_number() OVER (PARTITION BY id ORDER BY ord), color, signal, btrim(topic)
                FROM (
                    SELECT m.id, l.ord, l.color, l.signal, l.topic
                    FROM (
                        SELECT id, light_type, red_topic, yellow_topic,
                               COALESCE(NULLIF(btrim(green_topic), ''),
                                        substring(red_topic FROM '^([^/]+/[^/]+)') || '/lamp3/status') AS green
                        FROM monitoring.machines
                    ) m
                    CROSS JOIN LATERAL (VALUES
                        (1, 'red', 'stopped', m.red_topic),
                        (2, 'amber', CASE WHEN m.light_type = 2 THEN 'running' ELSE 'warning' END,
                                     CASE WHEN m.light_type = 2 THEN m.green ELSE m.yellow_topic END),
                        (3, 'green', 'running', CASE WHEN m.light_type = 2 THEN NULL ELSE m.green END)
                    ) AS l(ord, color, signal, topic)
                    WHERE NULLIF(btrim(l.topic), '') IS NOT NULL
                ) lamps;
                """);

            migrationBuilder.DropColumn(
                name: "green_topic",
                schema: "monitoring",
                table: "machines");

            migrationBuilder.DropColumn(
                name: "light_type",
                schema: "monitoring",
                table: "machines");

            migrationBuilder.DropColumn(
                name: "red_topic",
                schema: "monitoring",
                table: "machines");

            migrationBuilder.DropColumn(
                name: "yellow_topic",
                schema: "monitoring",
                table: "machines");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "green_topic",
                schema: "monitoring",
                table: "machines",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "light_type",
                schema: "monitoring",
                table: "machines",
                type: "integer",
                nullable: false,
                defaultValue: 3);

            migrationBuilder.AddColumn<string>(
                name: "red_topic",
                schema: "monitoring",
                table: "machines",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "yellow_topic",
                schema: "monitoring",
                table: "machines",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            // Colours are lost going back; each lamp returns to the topic of the signal it gave.
            migrationBuilder.Sql("""
                UPDATE monitoring.machines m SET
                    light_type   = (SELECT count(*) FROM monitoring.machine_lamps l WHERE l.machine_id = m.id),
                    red_topic    = (SELECT topic FROM monitoring.machine_lamps l WHERE l.machine_id = m.id AND l.signal = 'stopped'),
                    yellow_topic = (SELECT topic FROM monitoring.machine_lamps l WHERE l.machine_id = m.id AND l.signal = 'warning'),
                    green_topic  = (SELECT topic FROM monitoring.machine_lamps l WHERE l.machine_id = m.id AND l.signal = 'running');
                """);

            migrationBuilder.DropTable(
                name: "machine_lamps",
                schema: "monitoring");
        }
    }
}
