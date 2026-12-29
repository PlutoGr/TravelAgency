namespace TravelAgency.Supplier.Domain.Entities;

public sealed class ShowcaseDirection
{
    public Guid Id { get; set; }
    public Guid? SourceId { get; set; }
    public Guid CountryId { get; set; }
    public Guid DepartureCityId { get; set; }
    public Guid? ResortId { get; set; }
    public DateOnly DepartureFrom { get; set; }
    public DateOnly DepartureTo { get; set; }
    public bool Enabled { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public int Position { get; set; }
    public string Origin { get; set; } = "manual";
    public string? Note { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
