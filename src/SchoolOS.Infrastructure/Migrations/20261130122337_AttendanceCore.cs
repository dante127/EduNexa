using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SchoolOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AttendanceCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "attendance");

            migrationBuilder.AddColumn<string>(
                name: "attendance_mode",
                schema: "structure",
                table: "schools",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Daily");

            migrationBuilder.AddColumn<bool>(
                name: "staff_attendance_enabled",
                schema: "structure",
                table: "schools",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "teacher_correction_window_hours",
                schema: "structure",
                table: "schools",
                type: "integer",
                nullable: false,
                defaultValue: 48);

            migrationBuilder.CreateTable(
                name: "attendance_sessions",
                schema: "attendance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    class_section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attendance_date = table.Column<DateOnly>(type: "date", nullable: false),
                    session_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    period_number = table.Column<int>(type: "integer", nullable: true),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: true),
                    taken_by_staff_id = table.Column<Guid>(type: "uuid", nullable: false),
                    locked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attendance_sessions", x => x.id);
                    table.CheckConstraint("ck_attendance_sessions_period", "(session_type = 'Daily' AND period_number IS NULL) OR (session_type = 'Period' AND period_number BETWEEN 1 AND 12)");
                    table.CheckConstraint("ck_attendance_sessions_type", "session_type IN ('Daily', 'Period')");
                    table.ForeignKey(
                        name: "fk_attendance_sessions_class_sections_class_section_id",
                        column: x => x.class_section_id,
                        principalSchema: "structure",
                        principalTable: "class_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_attendance_sessions_staff_members_taken_by_staff_id",
                        column: x => x.taken_by_staff_id,
                        principalSchema: "staff",
                        principalTable: "staff_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_attendance_sessions_subjects_subject_id",
                        column: x => x.subject_id,
                        principalSchema: "structure",
                        principalTable: "subjects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "staff_attendance_records",
                schema: "attendance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    staff_member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attendance_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    recorded_by_staff_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_attendance_records", x => x.id);
                    table.CheckConstraint("ck_staff_attendance_status", "status IN ('Present', 'Absent', 'Late', 'Excused')");
                    table.ForeignKey(
                        name: "fk_staff_attendance_records_staff_members_recorded_by_staff_id",
                        column: x => x.recorded_by_staff_id,
                        principalSchema: "staff",
                        principalTable: "staff_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_staff_attendance_records_staff_members_staff_member_id",
                        column: x => x.staff_member_id,
                        principalSchema: "staff",
                        principalTable: "staff_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "attendance_records",
                schema: "attendance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    attendance_session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attendance_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    minutes_late = table.Column<int>(type: "integer", nullable: true),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    recorded_by_staff_id = table.Column<Guid>(type: "uuid", nullable: false),
                    corrected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    corrected_by_staff_id = table.Column<Guid>(type: "uuid", nullable: true),
                    correction_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attendance_records", x => x.id);
                    table.CheckConstraint("ck_attendance_records_correction", "(corrected_at IS NULL AND correction_reason IS NULL) OR (corrected_at IS NOT NULL AND correction_reason IS NOT NULL)");
                    table.CheckConstraint("ck_attendance_records_late", "minutes_late IS NULL OR minutes_late >= 0");
                    table.CheckConstraint("ck_attendance_records_status", "status IN ('Present', 'Absent', 'Late', 'Excused')");
                    table.ForeignKey(
                        name: "fk_attendance_records_attendance_sessions_attendance_session_id",
                        column: x => x.attendance_session_id,
                        principalSchema: "attendance",
                        principalTable: "attendance_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_attendance_records_staff_members_corrected_by_staff_id",
                        column: x => x.corrected_by_staff_id,
                        principalSchema: "staff",
                        principalTable: "staff_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_attendance_records_staff_members_recorded_by_staff_id",
                        column: x => x.recorded_by_staff_id,
                        principalSchema: "staff",
                        principalTable: "staff_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_attendance_records_students_student_id",
                        column: x => x.student_id,
                        principalSchema: "students",
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "identity",
                table: "role_permissions",
                columns: new[] { "permission_id", "role_id" },
                values: new object[,]
                {
                    { new Guid("1edbcc39-4135-d300-c46b-3b9151d3add2"), new Guid("849289eb-e846-1afd-e808-6d17a8249154") },
                    { new Guid("8929c905-c3a8-77e2-ffe5-3781d5a3115b"), new Guid("849289eb-e846-1afd-e808-6d17a8249154") }
                });

            migrationBuilder.UpdateData(
                schema: "structure",
                table: "schools",
                keyColumn: "id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111111"),
                columns: new[] { "attendance_mode", "staff_attendance_enabled", "teacher_correction_window_hours" },
                values: new object[] { "Daily", false, 48 });

            migrationBuilder.AddCheckConstraint(
                name: "ck_schools_attendance_mode",
                schema: "structure",
                table: "schools",
                sql: "attendance_mode IN ('Daily', 'Period', 'Both')");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_records_corrected_by_staff_id",
                schema: "attendance",
                table: "attendance_records",
                column: "corrected_by_staff_id");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_records_recorded_by_staff_id",
                schema: "attendance",
                table: "attendance_records",
                column: "recorded_by_staff_id");

            migrationBuilder.CreateIndex(
                name: "ix_records_student_date",
                schema: "attendance",
                table: "attendance_records",
                columns: new[] { "student_id", "attendance_date" });

            migrationBuilder.CreateIndex(
                name: "ux_attendance_records",
                schema: "attendance",
                table: "attendance_records",
                columns: new[] { "attendance_session_id", "student_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_attendance_sessions_subject_id",
                schema: "attendance",
                table: "attendance_sessions",
                column: "subject_id");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_sessions_taken_by_staff_id",
                schema: "attendance",
                table: "attendance_sessions",
                column: "taken_by_staff_id");

            migrationBuilder.CreateIndex(
                name: "ix_sessions_date",
                schema: "attendance",
                table: "attendance_sessions",
                column: "attendance_date");

            migrationBuilder.CreateIndex(
                name: "ux_attendance_sessions",
                schema: "attendance",
                table: "attendance_sessions",
                columns: new[] { "class_section_id", "attendance_date", "session_type", "period_number" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_staff_attendance_records_recorded_by_staff_id",
                schema: "attendance",
                table: "staff_attendance_records",
                column: "recorded_by_staff_id");

            migrationBuilder.CreateIndex(
                name: "ux_staff_attendance",
                schema: "attendance",
                table: "staff_attendance_records",
                columns: new[] { "staff_member_id", "attendance_date" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attendance_records",
                schema: "attendance");

            migrationBuilder.DropTable(
                name: "staff_attendance_records",
                schema: "attendance");

            migrationBuilder.DropTable(
                name: "attendance_sessions",
                schema: "attendance");

            migrationBuilder.DropCheckConstraint(
                name: "ck_schools_attendance_mode",
                schema: "structure",
                table: "schools");

            migrationBuilder.DeleteData(
                schema: "identity",
                table: "role_permissions",
                keyColumns: new[] { "permission_id", "role_id" },
                keyValues: new object[] { new Guid("1edbcc39-4135-d300-c46b-3b9151d3add2"), new Guid("849289eb-e846-1afd-e808-6d17a8249154") });

            migrationBuilder.DeleteData(
                schema: "identity",
                table: "role_permissions",
                keyColumns: new[] { "permission_id", "role_id" },
                keyValues: new object[] { new Guid("8929c905-c3a8-77e2-ffe5-3781d5a3115b"), new Guid("849289eb-e846-1afd-e808-6d17a8249154") });

            migrationBuilder.DropColumn(
                name: "attendance_mode",
                schema: "structure",
                table: "schools");

            migrationBuilder.DropColumn(
                name: "staff_attendance_enabled",
                schema: "structure",
                table: "schools");

            migrationBuilder.DropColumn(
                name: "teacher_correction_window_hours",
                schema: "structure",
                table: "schools");
        }
    }
}
