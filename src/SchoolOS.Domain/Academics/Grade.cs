namespace SchoolOS.Domain.Academics;

public sealed class Grade
{
    public Guid Id { get; set; }

    public Guid StudentId { get; set; }

    public Guid AssessmentId { get; set; }

    public Guid ComponentId { get; set; }

    public decimal Score { get; set; }

    public GradeStatus Status { get; set; } = GradeStatus.Draft;

    public Guid EnteredByStaffId { get; set; }

    public DateTimeOffset? SubmittedAt { get; set; }

    public Guid? ApprovedByUserId { get; set; }

    public DateTimeOffset? ApprovedAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }
}

public enum GradeStatus
{
    Draft,
    Submitted,
    Approved,
    Published
}
