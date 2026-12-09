using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlantDigitalization.Modules.CheckSheets.Data.Migrations
{
    /// <inheritdoc />
    public partial class PlainQualityCheckSheetTitle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The printed forms in use (customer scan, Nov 2026) carry the plain title. Only the seeded
            // wording is changed; a title an admin has edited in the form builder is left alone.
            migrationBuilder.Sql("""
                UPDATE checksheets.template_versions
                SET title = 'QUALITY CHECK SHEET'
                WHERE title = 'QUALITY CHECK SHEET - AFTER ADJUSTMENT CROSS CHECKED BY E1 & Above';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reversible by value: the old title cannot be told apart from forms that always had the plain one.
        }
    }
}
