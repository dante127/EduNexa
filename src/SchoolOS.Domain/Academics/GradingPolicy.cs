namespace SchoolOS.Domain.Academics;

public sealed class GradingPolicy
{
    public Guid Id { get; set; }

    /// <summary>Null = school default policy; otherwise applies to a specific grade level.</summary>
    public Guid? GradeLevelId { get; set; }

    public string NameEn { get; set; } = string.Empty;

    public string NameAr { get; set; } = string.Empty;

    public decimal PassMark { get; set; } = 50m;

    public RoundingMode RoundingMode { get; set; } = RoundingMode.HalfUp;

    public int DisplayDecimals { get; set; } = 2;
}

public enum RoundingMode
{
    HalfUp,
    HalfEven,
    Floor
}
