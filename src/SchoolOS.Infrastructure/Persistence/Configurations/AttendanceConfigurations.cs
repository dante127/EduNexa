using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SchoolOS.Domain.Attendance;

namespace SchoolOS.Infrastructure.Persistence.Configurations;

public sealed class AttendanceSessionConfiguration : IEntityTypeConfiguration<AttendanceSession>
{
    public void Configure(EntityTypeBuilder<AttendanceSession> builder)
    {
        builder.ToTable("attendance_sessions", AppModuleSchemas.Attendance, table =>
        {
            table.HasCheckConstraint("ck_attendance_sessions_type", "session_type IN ('Daily', 'Period')");
            table.HasCheckConstraint(
                "ck_attendance_sessions_period",
                "(session_type = 'Daily' AND period_number IS NULL) OR (session_type = 'Period' AND period_number BETWEEN 1 AND 12)");
        });

        builder.HasKey(session => session.Id);
        builder.Property(session => session.SessionType).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(session => session.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(session => new
            {
                session.ClassSectionId,
                session.AttendanceDate,
                session.SessionType,
                session.PeriodNumber
            })
            .IsUnique()
            .HasDatabaseName("ux_attendance_sessions")
            // NULLS NOT DISTINCT: otherwise two Daily sessions (NULL period) could coexist.
            .AreNullsDistinct(false);
        builder.HasIndex(session => session.AttendanceDate).HasDatabaseName("ix_sessions_date");

        builder.HasOne<Domain.Structure.ClassSection>()
            .WithMany()
            .HasForeignKey(session => session.ClassSectionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.Subject>()
            .WithMany()
            .HasForeignKey(session => session.SubjectId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Staff.StaffMember>()
            .WithMany()
            .HasForeignKey(session => session.TakenByStaffId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AttendanceRecordConfiguration : IEntityTypeConfiguration<AttendanceRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceRecord> builder)
    {
        builder.ToTable("attendance_records", AppModuleSchemas.Attendance, table =>
        {
            table.HasCheckConstraint(
                "ck_attendance_records_status",
                "status IN ('Present', 'Absent', 'Late', 'Excused')");
            table.HasCheckConstraint("ck_attendance_records_late", "minutes_late IS NULL OR minutes_late >= 0");
            // corrected_by_staff_id may be null when an admin without a staff profile corrects a
            // record; the acting user is still captured in the append-only audit trail.
            table.HasCheckConstraint(
                "ck_attendance_records_correction",
                "(corrected_at IS NULL AND correction_reason IS NULL) OR (corrected_at IS NOT NULL AND correction_reason IS NOT NULL)");
        });

        builder.HasKey(record => record.Id);
        builder.Property(record => record.Status).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(record => record.Reason).HasMaxLength(200);
        builder.Property(record => record.Note).HasMaxLength(500);
        builder.Property(record => record.CorrectionReason).HasMaxLength(300);
        builder.Property(record => record.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(record => new { record.AttendanceSessionId, record.StudentId })
            .IsUnique()
            .HasDatabaseName("ux_attendance_records");
        builder.HasIndex(record => new { record.StudentId, record.AttendanceDate })
            .HasDatabaseName("ix_records_student_date");

        builder.HasOne<AttendanceSession>()
            .WithMany()
            .HasForeignKey(record => record.AttendanceSessionId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Domain.Students.Student>()
            .WithMany()
            .HasForeignKey(record => record.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Staff.StaffMember>()
            .WithMany()
            .HasForeignKey(record => record.RecordedByStaffId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Staff.StaffMember>()
            .WithMany()
            .HasForeignKey(record => record.CorrectedByStaffId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StaffAttendanceRecordConfiguration : IEntityTypeConfiguration<StaffAttendanceRecord>
{
    public void Configure(EntityTypeBuilder<StaffAttendanceRecord> builder)
    {
        builder.ToTable("staff_attendance_records", AppModuleSchemas.Attendance, table =>
            table.HasCheckConstraint(
                "ck_staff_attendance_status",
                "status IN ('Present', 'Absent', 'Late', 'Excused')"));

        builder.HasKey(record => record.Id);
        builder.Property(record => record.Status).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(record => record.Note).HasMaxLength(300);
        builder.Property(record => record.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(record => new { record.StaffMemberId, record.AttendanceDate })
            .IsUnique()
            .HasDatabaseName("ux_staff_attendance");

        builder.HasOne<Domain.Staff.StaffMember>()
            .WithMany()
            .HasForeignKey(record => record.StaffMemberId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Staff.StaffMember>()
            .WithMany()
            .HasForeignKey(record => record.RecordedByStaffId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
