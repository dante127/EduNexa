namespace SchoolOS.Domain.Structure;

/// <summary>
/// One recurring weekly lesson slot in the timetable (docs/database-design.md §3).
/// Overlaps for the same teacher, classroom, or section in the same term are rejected by
/// PostgreSQL exclusion constraints (application checks provide friendly errors first).
/// </summary>
public sealed class TimetableSlot
{
    public Guid Id { get; set; }

    public Guid AcademicYearId { get; set; }

    public Guid AcademicTermId { get; set; }

    public Guid ClassSectionId { get; set; }

    public Guid SubjectId { get; set; }

    public Guid StaffMemberId { get; set; }

    public Guid ClassroomId { get; set; }

    /// <summary>0 = Sunday … 6 = Saturday (docs default school week: Sun–Thu).</summary>
    public int DayOfWeek { get; set; }

    public TimeOnly StartTime { get; set; }

    public TimeOnly EndTime { get; set; }
}
