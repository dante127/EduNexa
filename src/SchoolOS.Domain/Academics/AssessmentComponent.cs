namespace SchoolOS.Domain.Academics;

public sealed class AssessmentComponent
{
    public Guid Id { get; set; }

    public Guid AssessmentId { get; set; }

    public string Title { get; set; } = string.Empty;

    public decimal MaxMarks { get; set; }

    public decimal WeightPercent { get; set; }

    public int Sequence { get; set; }
}
