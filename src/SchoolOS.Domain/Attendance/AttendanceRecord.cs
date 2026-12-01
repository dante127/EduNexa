namespace SchoolOS.Domain.Attendance;

/// <summary>
/// One student's attendance in a session. Corrections are made in place but always capture
/// who/when/why, and the change is audited (docs/database-design.md §6).
/// </summary>
public sealed class AttendanceRecord
{
    public Guid Id { get; set; }

    public Guid AttendanceSessionId { get; set; }

    public Guid StudentId { get; set; }

    /// <summary>Denormalized from the session for efficient student-date queries.</summary>
    public DateOnly AttendanceDate { get; set; }

    public AttendanceStatus Status { get; set; } = AttendanceStatus.Present;

    public int? MinutesLate { get; set; }

    public string? Reason { get; set; }

    public string? Note { get; set; }

    public Guid RecordedByStaffId { get; set; }

    public DateTimeOffset? CorrectedAt { get; set; }

    public Guid? CorrectedByStaffId { get; set; }

    public string? CorrectionReason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public enum AttendanceStatus
{
    Present,
    Absent,
    Late,
    Excused
}
