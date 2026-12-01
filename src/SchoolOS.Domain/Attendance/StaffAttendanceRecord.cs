namespace SchoolOS.Domain.Attendance;

/// <summary>Optional per-day staff attendance record (Q4, config-gated).</summary>
public sealed class StaffAttendanceRecord
{
    public Guid Id { get; set; }

    public Guid StaffMemberId { get; set; }

    public DateOnly AttendanceDate { get; set; }

    public AttendanceStatus Status { get; set; } = AttendanceStatus.Present;

    public string? Note { get; set; }

    /// <summary>Null when an administrator without a staff profile records it; the user is audited.</summary>
    public Guid? RecordedByStaffId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
