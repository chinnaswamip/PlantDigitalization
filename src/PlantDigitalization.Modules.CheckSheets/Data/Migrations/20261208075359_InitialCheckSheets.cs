using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PlantDigitalization.Modules.CheckSheets.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCheckSheets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "checksheets");

            migrationBuilder.CreateSequence(
                name: "record_no_seq",
                schema: "checksheets");

            migrationBuilder.CreateTable(
                name: "breakdown_categories",
                schema: "checksheets",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    label = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_breakdown_categories", x => x.code);
                });

            migrationBuilder.CreateTable(
                name: "categories",
                schema: "checksheets",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    icon = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_categories", x => x.code);
                });

            migrationBuilder.CreateTable(
                name: "departments",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    head_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    engineer_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_departments", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "items",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_items", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "machines",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    machine_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    serial_no = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_machines", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "reasons",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    text = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    requires_detail = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reasons", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "shifts",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    symbol = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shifts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "waste_categories",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sub_label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    responsibility = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_waste_categories", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "templates",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    doc_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    wef = table.Column<DateOnly>(type: "date", nullable: false),
                    title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    category_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    form_kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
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
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_templates", x => x.id);
                    table.ForeignKey(
                        name: "fk_templates_categories_category_code",
                        column: x => x.category_code,
                        principalSchema: "checksheets",
                        principalTable: "categories",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "user_profiles",
                schema: "checksheets",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    designation = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    department_id = table.Column<Guid>(type: "uuid", nullable: true),
                    shift_code = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    engineer_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    approver_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    all_sheets = table.Column<bool>(type: "boolean", nullable: false),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_profiles", x => x.user_id);
                    table.ForeignKey(
                        name: "fk_user_profiles_departments_department_id",
                        column: x => x.department_id,
                        principalSchema: "checksheets",
                        principalTable: "departments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "department_templates",
                schema: "checksheets",
                columns: table => new
                {
                    department_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_department_templates", x => new { x.department_id, x.template_id });
                    table.ForeignKey(
                        name: "fk_department_templates_departments_department_id",
                        column: x => x.department_id,
                        principalSchema: "checksheets",
                        principalTable: "departments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_department_templates_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "checksheets",
                        principalTable: "templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "monthly_signoffs",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    subject = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    role_label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    signer_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sign_date = table.Column<DateOnly>(type: "date", nullable: false),
                    signed_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_monthly_signoffs", x => x.id);
                    table.ForeignKey(
                        name: "fk_monthly_signoffs_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "checksheets",
                        principalTable: "templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "submissions",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_no = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "nextval('checksheets.record_no_seq')"),
                    plant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    department_id = table.Column<Guid>(type: "uuid", nullable: true),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    form_kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    shift_code = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    item_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: true),
                    machine_text = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    machine_no = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    checked_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    engineer_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    e1sign = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    line_incharge = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    production = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    remarks = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    filled_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_by_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    approver_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approver_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_by_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    decided_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    decision_remark = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_submissions", x => x.id);
                    table.ForeignKey(
                        name: "fk_submissions_departments_department_id",
                        column: x => x.department_id,
                        principalSchema: "checksheets",
                        principalTable: "departments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_submissions_machines_machine_id",
                        column: x => x.machine_id,
                        principalSchema: "checksheets",
                        principalTable: "machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_submissions_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "checksheets",
                        principalTable: "templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "template_notes",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_template_notes", x => x.id);
                    table.ForeignKey(
                        name: "fk_template_notes_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "checksheets",
                        principalTable: "templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "template_sections",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    role_label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    is_optional = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_template_sections", x => x.id);
                    table.ForeignKey(
                        name: "fk_template_sections_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "checksheets",
                        principalTable: "templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "template_signoff_roles",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    role_label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_template_signoff_roles", x => x.id);
                    table.ForeignKey(
                        name: "fk_template_signoff_roles_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "checksheets",
                        principalTable: "templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "template_specs",
                schema: "checksheets",
                columns: table => new
                {
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    nominal = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    plus_tolerance = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    minus_tolerance = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    scale_min = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    scale_max = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    step = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_template_specs", x => x.template_id);
                    table.ForeignKey(
                        name: "fk_template_specs_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "checksheets",
                        principalTable: "templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_templates",
                schema: "checksheets",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_templates", x => new { x.user_id, x.template_id });
                    table.ForeignKey(
                        name: "fk_user_templates_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "checksheets",
                        principalTable: "templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_user_templates_user_profiles_user_id",
                        column: x => x.user_id,
                        principalSchema: "checksheets",
                        principalTable: "user_profiles",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "breakdown_details",
                schema: "checksheets",
                columns: table => new
                {
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stop_time = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    minutes_lost = table.Column<int>(type: "integer", nullable: false),
                    breakdown_type = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    spare_parts = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    corrective_action = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    log_remarks = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    done_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    verified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    loto = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    quality_after_repair = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_breakdown_details", x => x.submission_id);
                    table.ForeignKey(
                        name: "fk_breakdown_details_submissions_submission_id",
                        column: x => x.submission_id,
                        principalSchema: "checksheets",
                        principalTable: "submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "slider_details",
                schema: "checksheets",
                columns: table => new
                {
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    change_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    slider_from = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    slider_to = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    operator_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    line_incharge_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sign_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_slider_details", x => x.submission_id);
                    table.ForeignKey(
                        name: "fk_slider_details_submissions_submission_id",
                        column: x => x.submission_id,
                        principalSchema: "checksheets",
                        principalTable: "submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "submission_history",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    by_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    remark = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_submission_history", x => x.id);
                    table.ForeignKey(
                        name: "fk_submission_history_submissions_submission_id",
                        column: x => x.submission_id,
                        principalSchema: "checksheets",
                        principalTable: "submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "submission_photos",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stored_file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    captured_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_submission_photos", x => x.id);
                    table.ForeignKey(
                        name: "fk_submission_photos_submissions_submission_id",
                        column: x => x.submission_id,
                        principalSchema: "checksheets",
                        principalTable: "submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "submission_readings",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sample_no = table.Column<int>(type: "integer", nullable: false),
                    value = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    status = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    remark = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_submission_readings", x => x.id);
                    table.ForeignKey(
                        name: "fk_submission_readings_submissions_submission_id",
                        column: x => x.submission_id,
                        principalSchema: "checksheets",
                        principalTable: "submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "submission_responses",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    point_id = table.Column<Guid>(type: "uuid", nullable: true),
                    section_key = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    section_title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    point_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    frequency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    input_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    role = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    result = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    value = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    remark = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    reason_detail = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_submission_responses", x => x.id);
                    table.ForeignKey(
                        name: "fk_submission_responses_submissions_submission_id",
                        column: x => x.submission_id,
                        principalSchema: "checksheets",
                        principalTable: "submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "waste_quantities",
                schema: "checksheets",
                columns: table => new
                {
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    waste_category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_waste_quantities", x => new { x.submission_id, x.waste_category_id });
                    table.ForeignKey(
                        name: "fk_waste_quantities_submissions_submission_id",
                        column: x => x.submission_id,
                        principalSchema: "checksheets",
                        principalTable: "submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_waste_quantities_waste_categories_waste_category_id",
                        column: x => x.waste_category_id,
                        principalSchema: "checksheets",
                        principalTable: "waste_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "template_points",
                schema: "checksheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    local_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    frequency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    input_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    min_value = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                    max_value = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_template_points", x => x.id);
                    table.ForeignKey(
                        name: "fk_template_points_template_sections_section_id",
                        column: x => x.section_id,
                        principalSchema: "checksheets",
                        principalTable: "template_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "breakdown_problems",
                schema: "checksheets",
                columns: table => new
                {
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_breakdown_problems", x => new { x.submission_id, x.category_code });
                    table.ForeignKey(
                        name: "fk_breakdown_problems_breakdown_categories_category_code",
                        column: x => x.category_code,
                        principalSchema: "checksheets",
                        principalTable: "breakdown_categories",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_breakdown_problems_breakdown_details_submission_id",
                        column: x => x.submission_id,
                        principalSchema: "checksheets",
                        principalTable: "breakdown_details",
                        principalColumn: "submission_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_breakdown_problems_category_code",
                schema: "checksheets",
                table: "breakdown_problems",
                column: "category_code");

            migrationBuilder.CreateIndex(
                name: "ix_department_templates_template_id",
                schema: "checksheets",
                table: "department_templates",
                column: "template_id");

            migrationBuilder.CreateIndex(
                name: "ix_departments_plant_id_code",
                schema: "checksheets",
                table: "departments",
                columns: new[] { "plant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_items_plant_id_code",
                schema: "checksheets",
                table: "items",
                columns: new[] { "plant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_machines_plant_id_code",
                schema: "checksheets",
                table: "machines",
                columns: new[] { "plant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_monthly_signoffs_plant_id_template_id_month_subject_role_la",
                schema: "checksheets",
                table: "monthly_signoffs",
                columns: new[] { "plant_id", "template_id", "month", "subject", "role_label" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_monthly_signoffs_template_id",
                schema: "checksheets",
                table: "monthly_signoffs",
                column: "template_id");

            migrationBuilder.CreateIndex(
                name: "ix_reasons_kind_text",
                schema: "checksheets",
                table: "reasons",
                columns: new[] { "kind", "text" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_shifts_plant_id_code",
                schema: "checksheets",
                table: "shifts",
                columns: new[] { "plant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_submission_history_submission_id",
                schema: "checksheets",
                table: "submission_history",
                column: "submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_submission_photos_submission_id",
                schema: "checksheets",
                table: "submission_photos",
                column: "submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_submission_readings_submission_id",
                schema: "checksheets",
                table: "submission_readings",
                column: "submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_submission_responses_result",
                schema: "checksheets",
                table: "submission_responses",
                column: "result");

            migrationBuilder.CreateIndex(
                name: "ix_submission_responses_submission_id",
                schema: "checksheets",
                table: "submission_responses",
                column: "submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_submissions_approver_user_id_status",
                schema: "checksheets",
                table: "submissions",
                columns: new[] { "approver_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_submissions_created_by_status",
                schema: "checksheets",
                table: "submissions",
                columns: new[] { "created_by", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_submissions_department_id",
                schema: "checksheets",
                table: "submissions",
                column: "department_id");

            migrationBuilder.CreateIndex(
                name: "ix_submissions_machine_id",
                schema: "checksheets",
                table: "submissions",
                column: "machine_id");

            migrationBuilder.CreateIndex(
                name: "ix_submissions_plant_id_entry_date",
                schema: "checksheets",
                table: "submissions",
                columns: new[] { "plant_id", "entry_date" });

            migrationBuilder.CreateIndex(
                name: "ix_submissions_plant_id_template_id_entry_date",
                schema: "checksheets",
                table: "submissions",
                columns: new[] { "plant_id", "template_id", "entry_date" });

            migrationBuilder.CreateIndex(
                name: "ix_submissions_record_no",
                schema: "checksheets",
                table: "submissions",
                column: "record_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_submissions_template_id",
                schema: "checksheets",
                table: "submissions",
                column: "template_id");

            migrationBuilder.CreateIndex(
                name: "ix_template_notes_template_id",
                schema: "checksheets",
                table: "template_notes",
                column: "template_id");

            migrationBuilder.CreateIndex(
                name: "ix_template_points_section_id_sort_order",
                schema: "checksheets",
                table: "template_points",
                columns: new[] { "section_id", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_template_sections_template_id_key",
                schema: "checksheets",
                table: "template_sections",
                columns: new[] { "template_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_template_signoff_roles_template_id",
                schema: "checksheets",
                table: "template_signoff_roles",
                column: "template_id");

            migrationBuilder.CreateIndex(
                name: "ix_templates_category_code",
                schema: "checksheets",
                table: "templates",
                column: "category_code");

            migrationBuilder.CreateIndex(
                name: "ix_templates_doc_code",
                schema: "checksheets",
                table: "templates",
                column: "doc_code");

            migrationBuilder.CreateIndex(
                name: "ix_templates_key",
                schema: "checksheets",
                table: "templates",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_profiles_approver_user_id",
                schema: "checksheets",
                table: "user_profiles",
                column: "approver_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_profiles_department_id",
                schema: "checksheets",
                table: "user_profiles",
                column: "department_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_profiles_plant_id_employee_id",
                schema: "checksheets",
                table: "user_profiles",
                columns: new[] { "plant_id", "employee_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_templates_template_id",
                schema: "checksheets",
                table: "user_templates",
                column: "template_id");

            migrationBuilder.CreateIndex(
                name: "ix_waste_categories_number",
                schema: "checksheets",
                table: "waste_categories",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_waste_quantities_waste_category_id",
                schema: "checksheets",
                table: "waste_quantities",
                column: "waste_category_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "breakdown_problems",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "department_templates",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "items",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "monthly_signoffs",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "reasons",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "shifts",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "slider_details",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "submission_history",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "submission_photos",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "submission_readings",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "submission_responses",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "template_notes",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "template_points",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "template_signoff_roles",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "template_specs",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "user_templates",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "waste_quantities",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "breakdown_categories",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "breakdown_details",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "template_sections",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "user_profiles",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "waste_categories",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "submissions",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "departments",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "machines",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "templates",
                schema: "checksheets");

            migrationBuilder.DropTable(
                name: "categories",
                schema: "checksheets");

            migrationBuilder.DropSequence(
                name: "record_no_seq",
                schema: "checksheets");
        }
    }
}
