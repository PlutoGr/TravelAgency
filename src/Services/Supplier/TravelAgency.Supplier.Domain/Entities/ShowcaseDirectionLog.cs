namespace TravelAgency.Supplier.Domain.Entities;

public sealed class ShowcaseDirectionLog
{
    public Guid Id { get; set; }
    public Guid? DirectionId { get; set; }
    public DateTimeOffset At { get; set; }
    public Guid? ActorId { get; set; }
    public string ActorRole { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Details { get; set; } = "{}";
}
