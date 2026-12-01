namespace SchoolOS.Domain.Academics;

public sealed class Assessment
{
    public Guid Id { get; set; }

    public Guid AcademicTermId { get; set; }

    public Guid ClassSectionId { get; set; }

    public Guid SubjectId { get; set; }

    public Guid StaffMemberId { get; set; }

    public string Type { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public decimal MaxMarks { get; set; }

    public decimal WeightPercent { get; set; }

    public DateOnly AssessmentDate { get; set; }

    public AssessmentStatus Status { get; set; } = AssessmentStatus.Draft;
}

public enum AssessmentStatus
{
    Draft,
    Open,
    Closed,
    Approved,
    Published
}
