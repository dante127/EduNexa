namespace SchoolOS.Domain.Academics;

public sealed class GradeChange
{
    public Guid Id { get; set; }

    public Guid GradeId { get; set; }

    public decimal OldScore { get; set; }

    public decimal NewScore { get; set; }

    public string Reason { get; set; } = string.Empty;

    public Guid ChangedByUserId { get; set; }

    public DateTimeOffset ChangedAt { get; set; }
}
