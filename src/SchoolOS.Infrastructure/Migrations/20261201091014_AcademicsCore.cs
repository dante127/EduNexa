using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AcademicsCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "academics");

            migrationBuilder.CreateTable(
                name: "assessments",
                schema: "academics",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    academic_term_id = table.Column<Guid>(type: "uuid", nullable: false),
                    class_section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    staff_member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    max_marks = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    weight_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    assessment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assessments", x => x.id);
                    table.CheckConstraint("ck_assessments_max_marks", "max_marks > 0");
                    table.CheckConstraint("ck_assessments_status", "status IN ('Draft', 'Open', 'Closed', 'Approved', 'Published')");
                    table.CheckConstraint("ck_assessments_weight", "weight_percent >= 0 AND weight_percent <= 100");
                    table.ForeignKey(
                        name: "fk_assessments_academic_terms_academic_term_id",
                        column: x => x.academic_term_id,
                        principalSchema: "structure",
                        principalTable: "academic_terms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_assessments_class_sections_class_section_id",
                        column: x => x.class_section_id,
                        principalSchema: "structure",
                        principalTable: "class_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_assessments_staff_members_staff_member_id",
                        column: x => x.staff_member_id,
                        principalSchema: "staff",
                        principalTable: "staff_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_assessments_subjects_subject_id",
                        column: x => x.subject_id,
                        principalSchema: "structure",
                        principalTable: "subjects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "grading_policies",
                schema: "academics",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    grade_level_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name_en = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    name_ar = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    pass_mark = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    rounding_mode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    display_decimals = table.Column<int>(type: "integer", nullable: false, defaultValue: 2)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_grading_policies", x => x.id);
                    table.CheckConstraint("ck_grading_policies_decimals", "display_decimals >= 0 AND display_decimals <= 2");
                    table.CheckConstraint("ck_grading_policies_pass_mark", "pass_mark >= 0 AND pass_mark <= 100");
                    table.CheckConstraint("ck_grading_policies_rounding", "rounding_mode IN ('HalfUp', 'HalfEven', 'Floor')");
                    table.ForeignKey(
                        name: "fk_grading_policies_grade_levels_grade_level_id",
                        column: x => x.grade_level_id,
                        principalSchema: "structure",
                        principalTable: "grade_levels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "report_cards",
                schema: "academics",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    academic_term_id = table.Column<Guid>(type: "uuid", nullable: false),
                    overall_average = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    published_by_user_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_report_cards", x => x.id);
                    table.CheckConstraint("ck_report_cards_version", "version > 0");
                    table.ForeignKey(
                        name: "fk_report_cards_academic_terms_academic_term_id",
                        column: x => x.academic_term_id,
                        principalSchema: "structure",
                        principalTable: "academic_terms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_report_cards_students_student_id",
                        column: x => x.student_id,
                        principalSchema: "students",
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "term_subject_results",
                schema: "academics",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    academic_term_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    average = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    outcome = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    computed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_term_subject_results", x => x.id);
                    table.CheckConstraint("ck_term_subject_results_outcome", "outcome IN ('Pass', 'Fail')");
                    table.CheckConstraint("ck_term_subject_results_version", "version > 0");
                    table.ForeignKey(
                        name: "fk_term_subject_results_academic_terms_academic_term_id",
                        column: x => x.academic_term_id,
                        principalSchema: "structure",
                        principalTable: "academic_terms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_term_subject_results_students_student_id",
                        column: x => x.student_id,
                        principalSchema: "students",
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_term_subject_results_subjects_subject_id",
                        column: x => x.subject_id,
                        principalSchema: "structure",
                        principalTable: "subjects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "assessment_components",
                schema: "academics",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    assessment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    max_marks = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    weight_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assessment_components", x => x.id);
                    table.CheckConstraint("ck_assessment_components_max_marks", "max_marks > 0");
                    table.CheckConstraint("ck_assessment_components_sequence", "sequence > 0");
                    table.CheckConstraint("ck_assessment_components_weight", "weight_percent >= 0 AND weight_percent <= 100");
                    table.ForeignKey(
                        name: "fk_assessment_components_assessments_assessment_id",
                        column: x => x.assessment_id,
                        principalSchema: "academics",
                        principalTable: "assessments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "grades",
                schema: "academics",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assessment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    component_id = table.Column<Guid>(type: "uuid", nullable: false),
                    score = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    entered_by_staff_id = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_grades", x => x.id);
                    table.CheckConstraint("ck_grades_score", "score >= 0");
                    table.CheckConstraint("ck_grades_status", "status IN ('Draft', 'Submitted', 'Approved', 'Published')");
                    table.ForeignKey(
                        name: "fk_grades_assessment_components_component_id",
                        column: x => x.component_id,
                        principalSchema: "academics",
                        principalTable: "assessment_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grades_assessments_assessment_id",
                        column: x => x.assessment_id,
                        principalSchema: "academics",
                        principalTable: "assessments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grades_staff_members_entered_by_staff_id",
                        column: x => x.entered_by_staff_id,
                        principalSchema: "staff",
                        principalTable: "staff_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grades_students_student_id",
                        column: x => x.student_id,
                        principalSchema: "students",
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "grade_changes",
                schema: "academics",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    grade_id = table.Column<Guid>(type: "uuid", nullable: false),
                    old_score = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    new_score = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    changed_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_grade_changes", x => x.id);
                    table.ForeignKey(
                        name: "fk_grade_changes_grades_grade_id",
                        column: x => x.grade_id,
                        principalSchema: "academics",
                        principalTable: "grades",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_components",
                schema: "academics",
                table: "assessment_components",
                columns: new[] { "assessment_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_assessments_academic_term_id",
                schema: "academics",
                table: "assessments",
                column: "academic_term_id");

            migrationBuilder.CreateIndex(
                name: "ix_assessments_section_subject_term",
                schema: "academics",
                table: "assessments",
                columns: new[] { "class_section_id", "subject_id", "academic_term_id" });

            migrationBuilder.CreateIndex(
                name: "ix_assessments_staff_member_id",
                schema: "academics",
                table: "assessments",
                column: "staff_member_id");

            migrationBuilder.CreateIndex(
                name: "ix_assessments_status",
                schema: "academics",
                table: "assessments",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_assessments_subject_id",
                schema: "academics",
                table: "assessments",
                column: "subject_id");

            migrationBuilder.CreateIndex(
                name: "ix_grade_changes_grade",
                schema: "academics",
                table: "grade_changes",
                column: "grade_id");

            migrationBuilder.CreateIndex(
                name: "ix_grades_assessment",
                schema: "academics",
                table: "grades",
                column: "assessment_id");

            migrationBuilder.CreateIndex(
                name: "ix_grades_component",
                schema: "academics",
                table: "grades",
                column: "component_id");

            migrationBuilder.CreateIndex(
                name: "ix_grades_entered_by_staff_id",
                schema: "academics",
                table: "grades",
                column: "entered_by_staff_id");

            migrationBuilder.CreateIndex(
                name: "ix_grades_status",
                schema: "academics",
                table: "grades",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ux_grades",
                schema: "academics",
                table: "grades",
                columns: new[] { "student_id", "component_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_grading_policies_level",
                schema: "academics",
                table: "grading_policies",
                column: "grade_level_id",
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_report_cards_academic_term_id",
                schema: "academics",
                table: "report_cards",
                column: "academic_term_id");

            migrationBuilder.CreateIndex(
                name: "ux_report_cards",
                schema: "academics",
                table: "report_cards",
                columns: new[] { "student_id", "academic_term_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_term_subject_results_academic_term_id",
                schema: "academics",
                table: "term_subject_results",
                column: "academic_term_id");

            migrationBuilder.CreateIndex(
                name: "ix_term_subject_results_subject_id",
                schema: "academics",
                table: "term_subject_results",
                column: "subject_id");

            migrationBuilder.CreateIndex(
                name: "ux_term_results",
                schema: "academics",
                table: "term_subject_results",
                columns: new[] { "student_id", "academic_term_id", "subject_id", "version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "grade_changes",
                schema: "academics");

            migrationBuilder.DropTable(
                name: "grading_policies",
                schema: "academics");

            migrationBuilder.DropTable(
                name: "report_cards",
                schema: "academics");

            migrationBuilder.DropTable(
                name: "term_subject_results",
                schema: "academics");

            migrationBuilder.DropTable(
                name: "grades",
                schema: "academics");

            migrationBuilder.DropTable(
                name: "assessment_components",
                schema: "academics");

            migrationBuilder.DropTable(
                name: "assessments",
                schema: "academics");
        }
    }
}
