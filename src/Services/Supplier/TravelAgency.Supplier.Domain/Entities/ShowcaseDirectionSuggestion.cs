namespace TravelAgency.Supplier.Domain.Entities;

public sealed class ShowcaseDirectionSuggestion
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public Guid? DirectionId { get; set; }
    public Guid? SourceId { get; set; }
    public Guid CountryId { get; set; }
    public Guid DepartureCityId { get; set; }
    public Guid? ResortId { get; set; }
    public DateOnly? DepartureFrom { get; set; }
    public DateOnly? DepartureTo { get; set; }
    public string Reason { get; set; } = string.Empty;
    public int EstimatedRequestsPerDay { get; set; }
    public string State { get; set; } = "new";
    public string Provider { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}
