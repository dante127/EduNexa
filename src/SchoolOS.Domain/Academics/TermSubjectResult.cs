namespace SchoolOS.Domain.Academics;

public sealed class TermSubjectResult
{
    public Guid Id { get; set; }

    public Guid StudentId { get; set; }

    public Guid AcademicTermId { get; set; }

    public Guid SubjectId { get; set; }

    public decimal Average { get; set; }

    public ResultOutcome Outcome { get; set; }

    public int Version { get; set; } = 1;

    public DateTimeOffset ComputedAt { get; set; }
}

public enum ResultOutcome
{
    Pass,
    Fail
}
