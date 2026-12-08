using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlantDigitalization.Modules.CheckSheets.Data.Migrations
{
    /// <inheritdoc />
    public partial class FormVersionsFieldsNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_template_notes_templates_template_id",
                schema: "checksheets",
                table: "template_notes");

            migrationBuilder.DropForeignKey(
                name: "fk_template_sections_templates_template_id",
                schema: "checksheets",
                table: "template_sections");

            migrationBuilder.DropForeignKey(
                name: "fk_template_signoff_roles_templates_template_id",
                schema: "checksheets",
                table: "template_signoff_roles");

            migrationBuilder.DropForeignKey(
                name: "fk_template_specs_templates_template_id",
                schema: "checksheets",
                table: "template_specs");

            migrationBuilder.RenameColumn(
                name: "template_id",
                schema: "checksheets",
                table: "template_specs",
                newName: "template_version_id");

            migrationBuilder.RenameColumn(
                name: "template_id",
                schema: "checksheets",
                table: "template_signoff_roles",
                newName: "template_version_id");

            migrationBuilder.RenameIndex(
                name: "ix_template_signoff_roles_template_id",
                schema: "checksheets",
                table: "template_signoff_roles",
                newName: "ix_template_signoff_roles_template_version_id");

            migrationBuilder.RenameColumn(
                name: "template_id",
                schema: "checksheets",
                table: "template_sections",
                newName: "template_version_id");

            migrationBuilder.RenameIndex(
                name: "ix_template_sections_template_id_key",
                schema: "checksheets",
                table: "template_sections",
                newName: "ix_template_sections_template_version_id_key");

            migrationBuilder.RenameColumn(
                name: "template_id",
                schema: "checksheets",
                table: "template_notes",
                newName: "template_version_id");

            migrationBuilder.RenameIndex(
                name: "ix_template_notes_template_id",
                schema: "checksheets",
                table: "template_notes",
                newName: "ix_template_notes_template_version_id");

            migrationBuilder.AddColumn<bool>(
                name: "receive_emails",
                schema: "checksheets",
                table: "user_profiles",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "created_utc",
                schema: "checksheets",
                table: "templates",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "template_version_id",
                schema: "checksheets",
                table: "submissions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateTable(
                name: "notification_settings",
                schema: "checksheets",
                columns: table => new
                {
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    on_submitted = table.Column<bool>(type: "boolean", nullable: false),
                    on_sent_back = table.Column<bool>(type: "boolean", nullable: false),
                    on_approved = table.Column<bool>(type: "boolean", nullable: false),
                    reminder_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    reminder_after_hours = table.Column<int>(type: "integer", nullable: false),
                    reminder_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    last_reminder_date = table.Column<DateOnly>(type: "date", nullable: true),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notification_settings", x => x.plant_id);
                });

            migrationBuilder.CreateTable(
                name: "submission_field_values",
                schema: "checksheets",
                columns: table => new
                {
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    field_id = table.Column<Guid>(type: "uuid", nullable: false),
                    field_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    value = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    number_value = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_submission_field_values", x => new { x.submission_id, x.field_id });
                    table.ForeignKey(
                        name: "fk_submission_field_values_submissions_submission_id",
                        column: x => x.submission_id,
                        principalSchema: "checksheets",
                        principalTable: "submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "template_versions",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_no = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    doc_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    wef = table.Column<DateOnly>(type: "date", nullable: false),
                    title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    printed_department = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    default_item = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    default_machine = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    shift_based = table.Column<bool>(type: "boolean", nullable: false),
                    symbol_mode = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    requires_checked_by = table.Column<bool>(type: "boolean", nullable: false),
                    checked_by_label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    has_production = table.Column<bool>(type: "boolean", nullable: false),
                    has_e1sign = table.Column<bool>(type: "boolean", nullable: false),
                    has_line_incharge = table.Column<bool>(type: "boolean", nullable: false),
                    machine_no_separate = table.Column<bool>(type: "boolean", nullable: false),
                    hide_item = table.Column<bool>(type: "boolean", nullable: false),
                    item_row = table.Column<bool>(type: "boolean", nullable: false),
                    print_layout = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    change_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    published_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    published_by = table.Column<Guid>(type: "uuid", nullable: true),
                    retired_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_template_versions", x => x.id);
                    table.ForeignKey(
                        name: "fk_template_versions_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "checksheets",
                        principalTable: "templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Every existing form becomes version 1, published, printed on its paper form. The version shares the form's id,
            // so sections, specs, notes, sign-off boxes and submissions keep pointing at the same value.
            migrationBuilder.Sql("""
                INSERT INTO checksheets.template_versions
                    (id, template_id, version_no, status, doc_code, wef, title, name, printed_department, default_item, default_machine,
                     shift_based, symbol_mode, requires_checked_by, checked_by_label, has_production, has_e1sign, has_line_incharge,
                     machine_no_separate, hide_item, item_row, print_layout, change_note, created_utc, published_utc)
                SELECT id, id, 1, 'published', doc_code, wef, title, name, printed_department, default_item, default_machine,
                     shift_based, symbol_mode, requires_checked_by, checked_by_label, has_production, has_e1sign, has_line_incharge,
                     machine_no_separate, hide_item, item_row, 'paper:' || key, 'Approved paper form', updated_utc, updated_utc
                FROM checksheets.templates;
                UPDATE checksheets.templates SET created_utc = updated_utc;
                UPDATE checksheets.submissions SET template_version_id = template_id;
                """);

            migrationBuilder.DropIndex(
                name: "ix_templates_doc_code",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "checked_by_label",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "default_item",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "default_machine",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "doc_code",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "has_e1sign",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "has_line_incharge",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "has_production",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "hide_item",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "item_row",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "machine_no_separate",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "name",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "printed_department",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "requires_checked_by",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "shift_based",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "symbol_mode",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "title",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "wef",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.CreateTable(
                name: "template_fields",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    field_type = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    is_required = table.Column<bool>(type: "boolean", nullable: false),
                    options = table.Column<List<string>>(type: "text[]", nullable: false),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    min_value = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: true),
                    max_value = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: true),
                    placement = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_template_fields", x => x.id);
                    table.ForeignKey(
                        name: "fk_template_fields_template_versions_template_version_id",
                        column: x => x.template_version_id,
                        principalSchema: "checksheets",
                        principalTable: "template_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_submissions_template_version_id",
                schema: "checksheets",
                table: "submissions",
                column: "template_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_submission_field_values_field_key",
                schema: "checksheets",
                table: "submission_field_values",
                column: "field_key");

            migrationBuilder.CreateIndex(
                name: "ix_template_fields_template_version_id_key",
                schema: "checksheets",
                table: "template_fields",
                columns: new[] { "template_version_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_template_versions_doc_code",
                schema: "checksheets",
                table: "template_versions",
                column: "doc_code");

            migrationBuilder.CreateIndex(
                name: "ix_template_versions_template_id_version_no",
                schema: "checksheets",
                table: "template_versions",
                columns: new[] { "template_id", "version_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_template_versions_published",
                schema: "checksheets",
                table: "template_versions",
                column: "template_id",
                unique: true,
                filter: "status = 'published'");

            migrationBuilder.AddForeignKey(
                name: "fk_submissions_template_versions_template_version_id",
                schema: "checksheets",
                table: "submissions",
                column: "template_version_id",
                principalSchema: "checksheets",
                principalTable: "template_versions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_template_notes_template_versions_template_version_id",
                schema: "checksheets",
                table: "template_notes",
                column: "template_version_id",
                principalSchema: "checksheets",
                principalTable: "template_versions",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_template_sections_template_versions_template_version_id",
                schema: "checksheets",
                table: "template_sections",
                column: "template_version_id",
                principalSchema: "checksheets",
                principalTable: "template_versions",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_template_signoff_roles_template_versions_template_version_id",
                schema: "checksheets",
                table: "template_signoff_roles",
                column: "template_version_id",
                principalSchema: "checksheets",
                principalTable: "template_versions",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_template_specs_template_versions_template_version_id",
                schema: "checksheets",
                table: "template_specs",
                column: "template_version_id",
                principalSchema: "checksheets",
                principalTable: "template_versions",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_submissions_template_versions_template_version_id",
                schema: "checksheets",
                table: "submissions");

            migrationBuilder.DropForeignKey(
                name: "fk_template_notes_template_versions_template_version_id",
                schema: "checksheets",
                table: "template_notes");

            migrationBuilder.DropForeignKey(
                name: "fk_template_sections_template_versions_template_version_id",
                schema: "checksheets",
                table: "template_sections");

            migrationBuilder.DropForeignKey(
                name: "fk_template_signoff_roles_template_versions_template_version_id",
                schema: "checksheets",
                table: "template_signoff_roles");

            migrationBuilder.DropForeignKey(
                name: "fk_template_specs_template_versions_template_version_id",
                schema: "checksheets",
                table: "template_specs");

            migrationBuilder.DropTable(
                name: "notification_settings",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "submission_field_values",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "template_fields",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "template_versions",
                schema: "checksheets");

            migrationBuilder.DropIndex(
                name: "ix_submissions_template_version_id",
                schema: "checksheets",
                table: "submissions");

            migrationBuilder.DropColumn(
                name: "receive_emails",
                schema: "checksheets",
                table: "user_profiles");

            migrationBuilder.DropColumn(
                name: "created_utc",
                schema: "checksheets",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "template_version_id",
                schema: "checksheets",
                table: "submissions");

            migrationBuilder.RenameColumn(
                name: "template_version_id",
                schema: "checksheets",
                table: "template_specs",
                newName: "template_id");

            migrationBuilder.RenameColumn(
                name: "template_version_id",
                schema: "checksheets",
                table: "template_signoff_roles",
                newName: "template_id");

            migrationBuilder.RenameIndex(
                name: "ix_template_signoff_roles_template_version_id",
                schema: "checksheets",
                table: "template_signoff_roles",
                newName: "ix_template_signoff_roles_template_id");

            migrationBuilder.RenameColumn(
                name: "template_version_id",
                schema: "checksheets",
                table: "template_sections",
                newName: "template_id");

            migrationBuilder.RenameIndex(
                name: "ix_template_sections_template_version_id_key",
                schema: "checksheets",
                table: "template_sections",
                newName: "ix_template_sections_template_id_key");

            migrationBuilder.RenameColumn(
                name: "template_version_id",
                schema: "checksheets",
                table: "template_notes",
                newName: "template_id");

            migrationBuilder.RenameIndex(
                name: "ix_template_notes_template_version_id",
                schema: "checksheets",
                table: "template_notes",
                newName: "ix_template_notes_template_id");

            migrationBuilder.AddColumn<string>(
                name: "checked_by_label",
                schema: "checksheets",
                table: "templates",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "default_item",
                schema: "checksheets",
                table: "templates",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "default_machine",
                schema: "checksheets",
                table: "templates",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "doc_code",
                schema: "checksheets",
                table: "templates",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "has_e1sign",
                schema: "checksheets",
                table: "templates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "has_line_incharge",
                schema: "checksheets",
                table: "templates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "has_production",
                schema: "checksheets",
                table: "templates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "hide_item",
                schema: "checksheets",
                table: "templates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "item_row",
                schema: "checksheets",
                table: "templates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "machine_no_separate",
                schema: "checksheets",
                table: "templates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "name",
                schema: "checksheets",
                table: "templates",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "printed_department",
                schema: "checksheets",
                table: "templates",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "requires_checked_by",
                schema: "checksheets",
                table: "templates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "shift_based",
                schema: "checksheets",
                table: "templates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "symbol_mode",
                schema: "checksheets",
                table: "templates",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "title",
                schema: "checksheets",
                table: "templates",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateOnly>(
                name: "wef",
                schema: "checksheets",
                table: "templates",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.CreateIndex(
                name: "ix_templates_doc_code",
                schema: "checksheets",
                table: "templates",
                column: "doc_code");

            migrationBuilder.AddForeignKey(
                name: "fk_template_notes_templates_template_id",
                schema: "checksheets",
                table: "template_notes",
                column: "template_id",
                principalSchema: "checksheets",
                principalTable: "templates",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_template_sections_templates_template_id",
                schema: "checksheets",
                table: "template_sections",
                column: "template_id",
                principalSchema: "checksheets",
                principalTable: "templates",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_template_signoff_roles_templates_template_id",
                schema: "checksheets",
                table: "template_signoff_roles",
                column: "template_id",
                principalSchema: "checksheets",
                principalTable: "templates",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_template_specs_templates_template_id",
                schema: "checksheets",
                table: "template_specs",
                column: "template_id",
                principalSchema: "checksheets",
                principalTable: "templates",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
