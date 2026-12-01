namespace SchoolOS.Domain.Academics;

public sealed class ReportCard
{
    public Guid Id { get; set; }

    public Guid StudentId { get; set; }

    public Guid AcademicTermId { get; set; }

    public decimal OverallAverage { get; set; }

    public int Version { get; set; } = 1;

    public DateTimeOffset PublishedAt { get; set; }

    public Guid PublishedByUserId { get; set; }
}
