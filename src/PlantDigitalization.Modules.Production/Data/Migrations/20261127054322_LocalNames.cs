using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlantDigitalization.Modules.Production.Data.Migrations
{
    /// <inheritdoc />
    public partial class LocalNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "local_name",
                schema: "production",
                table: "reject_reasons",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "local_name",
                schema: "production",
                table: "downtime_reasons",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "local_name",
                schema: "production",
                table: "check_templates",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "local_text",
                schema: "production",
                table: "check_items",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "local_name",
                schema: "production",
                table: "reject_reasons");

            migrationBuilder.DropColumn(
                name: "local_name",
                schema: "production",
                table: "downtime_reasons");

            migrationBuilder.DropColumn(
                name: "local_name",
                schema: "production",
                table: "check_templates");

            migrationBuilder.DropColumn(
                name: "local_text",
                schema: "production",
                table: "check_items");
        }
    }
}
