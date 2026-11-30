using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TimetableSlots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // GiST support for equality operators on uuid/int, needed by the exclusion
            // constraints below (docs/database-design.md §3).
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist");

            migrationBuilder.CreateTable(
                name: "timetable_slots",
                schema: "structure",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    academic_year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    academic_term_id = table.Column<Guid>(type: "uuid", nullable: false),
                    class_section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    staff_member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classroom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day_of_week = table.Column<int>(type: "integer", nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_timetable_slots", x => x.id);
                    table.CheckConstraint("ck_timetable_slots_day_of_week", "day_of_week BETWEEN 0 AND 6");
                    table.CheckConstraint("ck_timetable_slots_time_order", "end_time > start_time");
                    table.ForeignKey(
                        name: "fk_timetable_slots_academic_terms_academic_term_id",
                        column: x => x.academic_term_id,
                        principalSchema: "structure",
                        principalTable: "academic_terms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_timetable_slots_academic_years_academic_year_id",
                        column: x => x.academic_year_id,
                        principalSchema: "structure",
                        principalTable: "academic_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_timetable_slots_class_sections_class_section_id",
                        column: x => x.class_section_id,
                        principalSchema: "structure",
                        principalTable: "class_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_timetable_slots_classrooms_classroom_id",
                        column: x => x.classroom_id,
                        principalSchema: "structure",
                        principalTable: "classrooms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_timetable_slots_staff_members_staff_member_id",
                        column: x => x.staff_member_id,
                        principalSchema: "staff",
                        principalTable: "staff_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_timetable_slots_subjects_subject_id",
                        column: x => x.subject_id,
                        principalSchema: "structure",
                        principalTable: "subjects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_timetable_slots_academic_term_id",
                schema: "structure",
                table: "timetable_slots",
                column: "academic_term_id");

            migrationBuilder.CreateIndex(
                name: "ix_timetable_slots_academic_year_id",
                schema: "structure",
                table: "timetable_slots",
                column: "academic_year_id");

            migrationBuilder.CreateIndex(
                name: "ix_timetable_slots_class_section_id",
                schema: "structure",
                table: "timetable_slots",
                column: "class_section_id");

            migrationBuilder.CreateIndex(
                name: "ix_timetable_slots_classroom_id",
                schema: "structure",
                table: "timetable_slots",
                column: "classroom_id");

            migrationBuilder.CreateIndex(
                name: "ix_timetable_slots_staff_member_id",
                schema: "structure",
                table: "timetable_slots",
                column: "staff_member_id");

            migrationBuilder.CreateIndex(
                name: "ix_timetable_slots_subject_id",
                schema: "structure",
                table: "timetable_slots",
                column: "subject_id");

            migrationBuilder.CreateIndex(
                name: "ux_timetable_exact",
                schema: "structure",
                table: "timetable_slots",
                columns: new[] { "class_section_id", "academic_term_id", "day_of_week", "start_time" },
                unique: true);

            // DB-enforced backstop for double-booking: same teacher, classroom, or section
            // cannot have two overlapping slots in the same term/day. Application checks run
            // first for friendly errors; these constraints handle concurrent inserts
            // (docs/database-design.md §3). Minutes since midnight make a plain int4range
            // usable for a time-of-day range.
            migrationBuilder.Sql("""
                ALTER TABLE structure.timetable_slots
                  ADD CONSTRAINT ex_timetable_staff_overlap EXCLUDE USING gist (
                    staff_member_id WITH =,
                    academic_term_id WITH =,
                    day_of_week WITH =,
                    int4range(
                      (extract(epoch FROM start_time) / 60)::int,
                      (extract(epoch FROM end_time) / 60)::int
                    ) WITH &&
                  );
                """);

            migrationBuilder.Sql("""
                ALTER TABLE structure.timetable_slots
                  ADD CONSTRAINT ex_timetable_classroom_overlap EXCLUDE USING gist (
                    classroom_id WITH =,
                    academic_term_id WITH =,
                    day_of_week WITH =,
                    int4range(
                      (extract(epoch FROM start_time) / 60)::int,
                      (extract(epoch FROM end_time) / 60)::int
                    ) WITH &&
                  );
                """);

            migrationBuilder.Sql("""
                ALTER TABLE structure.timetable_slots
                  ADD CONSTRAINT ex_timetable_section_overlap EXCLUDE USING gist (
                    class_section_id WITH =,
                    academic_term_id WITH =,
                    day_of_week WITH =,
                    int4range(
                      (extract(epoch FROM start_time) / 60)::int,
                      (extract(epoch FROM end_time) / 60)::int
                    ) WITH &&
                  );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "timetable_slots",
                schema: "structure");
        }
    }
}
