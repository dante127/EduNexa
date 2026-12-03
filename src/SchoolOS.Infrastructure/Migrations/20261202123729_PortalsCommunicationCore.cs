using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PortalsCommunicationCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "communication");

            migrationBuilder.EnsureSchema(
                name: "learning");

            migrationBuilder.CreateTable(
                name: "announcements",
                schema: "communication",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    title_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    title_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    body_en = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    body_ar = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    audience = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    grade_level_id = table.Column<Guid>(type: "uuid", nullable: true),
                    class_section_id = table.Column<Guid>(type: "uuid", nullable: true),
                    publish_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    is_published = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_announcements", x => x.id);
                    table.CheckConstraint("ck_announcements_audience", "audience IN ('All', 'Staff', 'Parents', 'Students')");
                    table.CheckConstraint("ck_announcements_section_scope", "class_section_id IS NULL OR grade_level_id IS NOT NULL");
                    table.CheckConstraint("ck_announcements_window", "expires_at IS NULL OR publish_at IS NULL OR expires_at > publish_at");
                    table.ForeignKey(
                        name: "fk_announcements_class_sections_class_section_id",
                        column: x => x.class_section_id,
                        principalSchema: "structure",
                        principalTable: "class_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_announcements_grade_levels_grade_level_id",
                        column: x => x.grade_level_id,
                        principalSchema: "structure",
                        principalTable: "grade_levels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "homework_assignments",
                schema: "learning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    class_section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    academic_term_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    title_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    instructions_en = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    instructions_ar = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    assigned_on = table.Column<DateOnly>(type: "date", nullable: false),
                    due_on = table.Column<DateOnly>(type: "date", nullable: false),
                    is_published = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_homework_assignments", x => x.id);
                    table.CheckConstraint("ck_homework_due_after_assigned", "due_on >= assigned_on");
                    table.ForeignKey(
                        name: "fk_homework_assignments_academic_terms_academic_term_id",
                        column: x => x.academic_term_id,
                        principalSchema: "structure",
                        principalTable: "academic_terms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_homework_assignments_class_sections_class_section_id",
                        column: x => x.class_section_id,
                        principalSchema: "structure",
                        principalTable: "class_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_homework_assignments_subjects_subject_id",
                        column: x => x.subject_id,
                        principalSchema: "structure",
                        principalTable: "subjects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "notification_preferences",
                schema: "communication",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    in_app_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    absence_alerts = table.Column<bool>(type: "boolean", nullable: false),
                    grade_alerts = table.Column<bool>(type: "boolean", nullable: false),
                    finance_alerts = table.Column<bool>(type: "boolean", nullable: false),
                    announcement_alerts = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notification_preferences", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                schema: "communication",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    title_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    title_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    body_en = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    body_ar = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    link_path = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notifications", x => x.id);
                    table.CheckConstraint("ck_notifications_kind", "kind IN ('Absence', 'GradePublished', 'InvoiceIssued', 'PaymentReceived', 'Announcement')");
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                schema: "communication",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    recipient_address = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    recipient_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    subject_en = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    subject_ar = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    body_en = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    body_ar = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    link_path = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_messages", x => x.id);
                    table.CheckConstraint("ck_outbox_messages_status", "status IN ('Pending', 'Processing', 'Sent', 'Failed', 'DeadLettered')");
                });

            migrationBuilder.CreateTable(
                name: "homework_submissions",
                schema: "learning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    homework_assignment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    feedback = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    score = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_homework_submissions", x => x.id);
                    table.CheckConstraint("ck_homework_submissions_status", "status IN ('Submitted', 'Late', 'Missing', 'Graded')");
                    table.ForeignKey(
                        name: "fk_homework_submissions_homework_assignments_homework_assignme",
                        column: x => x.homework_assignment_id,
                        principalSchema: "learning",
                        principalTable: "homework_assignments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_homework_submissions_students_student_id",
                        column: x => x.student_id,
                        principalSchema: "students",
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_announcements_audience",
                schema: "communication",
                table: "announcements",
                columns: new[] { "audience", "grade_level_id" });

            migrationBuilder.CreateIndex(
                name: "ix_announcements_class_section_id",
                schema: "communication",
                table: "announcements",
                column: "class_section_id");

            migrationBuilder.CreateIndex(
                name: "ix_announcements_grade_level_id",
                schema: "communication",
                table: "announcements",
                column: "grade_level_id");

            migrationBuilder.CreateIndex(
                name: "ix_announcements_published",
                schema: "communication",
                table: "announcements",
                columns: new[] { "is_published", "publish_at" });

            migrationBuilder.CreateIndex(
                name: "ix_homework_assignments_academic_term_id",
                schema: "learning",
                table: "homework_assignments",
                column: "academic_term_id");

            migrationBuilder.CreateIndex(
                name: "ix_homework_assignments_subject_id",
                schema: "learning",
                table: "homework_assignments",
                column: "subject_id");

            migrationBuilder.CreateIndex(
                name: "ix_homework_section_due",
                schema: "learning",
                table: "homework_assignments",
                columns: new[] { "class_section_id", "due_on" });

            migrationBuilder.CreateIndex(
                name: "ix_homework_submissions_student",
                schema: "learning",
                table: "homework_submissions",
                column: "student_id");

            migrationBuilder.CreateIndex(
                name: "ux_homework_submissions",
                schema: "learning",
                table: "homework_submissions",
                columns: new[] { "homework_assignment_id", "student_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_notification_preferences_user",
                schema: "communication",
                table: "notification_preferences",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notifications_timeline",
                schema: "communication",
                table: "notifications",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_unread",
                schema: "communication",
                table: "notifications",
                columns: new[] { "user_id", "read_at" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_due",
                schema: "communication",
                table: "outbox_messages",
                columns: new[] { "status", "next_attempt_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "announcements",
                schema: "communication");

            migrationBuilder.DropTable(
                name: "homework_submissions",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "notification_preferences",
                schema: "communication");

            migrationBuilder.DropTable(
                name: "notifications",
                schema: "communication");

            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "communication");

            migrationBuilder.DropTable(
                name: "homework_assignments",
                schema: "learning");
        }
    }
}
