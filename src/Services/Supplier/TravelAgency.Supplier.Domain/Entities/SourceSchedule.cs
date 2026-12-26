namespace TravelAgency.Supplier.Domain.Entities;

public sealed class SourceSchedule
{
    public Guid Id { get; set; }
    public Guid SourceId { get; set; }
    public string JobKind { get; set; } = string.Empty;
    public int? IntervalMinutes { get; set; }
    public TimeOnly? DailyAt { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTimeOffset? NextRunAt { get; set; }

    public Source? Source { get; set; }
}
