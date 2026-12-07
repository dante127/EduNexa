using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReportsIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_enrollments_academic_year_id",
                schema: "students",
                table: "enrollments");

            migrationBuilder.CreateIndex(
                name: "ix_enrollments_status_end",
                schema: "students",
                table: "enrollments",
                columns: new[] { "status", "end_date" });

            migrationBuilder.CreateIndex(
                name: "ix_enrollments_year_grade_section",
                schema: "students",
                table: "enrollments",
                columns: new[] { "academic_year_id", "grade_level_id", "class_section_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_action",
                schema: "audit",
                table: "audit_logs",
                columns: new[] { "action", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_module",
                schema: "audit",
                table: "audit_logs",
                columns: new[] { "module", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_enrollments_status_end",
                schema: "students",
                table: "enrollments");

            migrationBuilder.DropIndex(
                name: "ix_enrollments_year_grade_section",
                schema: "students",
                table: "enrollments");

            migrationBuilder.DropIndex(
                name: "ix_audit_logs_action",
                schema: "audit",
                table: "audit_logs");

            migrationBuilder.DropIndex(
                name: "ix_audit_logs_module",
                schema: "audit",
                table: "audit_logs");

            migrationBuilder.CreateIndex(
                name: "ix_enrollments_academic_year_id",
                schema: "students",
                table: "enrollments",
                column: "academic_year_id");
        }
    }
}
