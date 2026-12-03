namespace SchoolOS.Domain.Learning;

/// <summary>
/// A homework assignment published to one section for one subject within a term
/// (docs/requirements.md §4.8). Instructions are stored in both languages so the
/// portal can render them without a translation service.
/// </summary>
public sealed class HomeworkAssignment
{
    public Guid Id { get; set; }

    public Guid ClassSectionId { get; set; }

    public Guid SubjectId { get; set; }

    public Guid AcademicTermId { get; set; }

    public Guid CreatedByUserId { get; set; }

    public string TitleEn { get; set; } = string.Empty;

    public string TitleAr { get; set; } = string.Empty;

    public string InstructionsEn { get; set; } = string.Empty;

    public string InstructionsAr { get; set; } = string.Empty;

    public DateOnly AssignedOn { get; set; }

    public DateOnly DueOn { get; set; }

    /// <summary>Drafts are visible only to staff; publishing exposes them to the portal.</summary>
    public bool IsPublished { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Submission states for a homework assignment (docs/requirements.md §4.8).</summary>
public enum HomeworkSubmissionStatus
{
    Submitted = 0,
    Late = 1,
    Missing = 2,
    Graded = 3
}

/// <summary>
/// One student's submission state for one assignment. Teachers record submissions and
/// feedback; students see their own row through the portal.
/// </summary>
public sealed class HomeworkSubmission
{
    public Guid Id { get; set; }

    public Guid HomeworkAssignmentId { get; set; }

    public Guid StudentId { get; set; }

    public HomeworkSubmissionStatus Status { get; set; } = HomeworkSubmissionStatus.Missing;

    public DateTimeOffset? SubmittedAt { get; set; }

    public string? Note { get; set; }

    public string? Feedback { get; set; }

    public decimal? Score { get; set; }

    public Guid? RecordedByUserId { get; set; }

    public DateTimeOffset? RecordedAt { get; set; }
}
