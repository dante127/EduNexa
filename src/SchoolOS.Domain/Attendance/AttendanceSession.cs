namespace SchoolOS.Domain.Attendance;

/// <summary>
/// One attendance-taking session: daily homeroom or one timetable period
/// (docs/database-design.md §6). A session is unique per section/date/type/period.
/// </summary>
public sealed class AttendanceSession
{
    public Guid Id { get; set; }

    public Guid ClassSectionId { get; set; }

    public DateOnly AttendanceDate { get; set; }

    public AttendanceSessionType SessionType { get; set; } = AttendanceSessionType.Daily;

    /// <summary>1–12 for period sessions; null for daily sessions.</summary>
    public int? PeriodNumber { get; set; }

    public Guid? SubjectId { get; set; }

    public Guid TakenByStaffId { get; set; }

    public DateTimeOffset? LockedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public enum AttendanceSessionType
{
    Daily,
    Period
}
