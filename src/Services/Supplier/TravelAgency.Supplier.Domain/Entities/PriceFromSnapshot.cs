namespace TravelAgency.Supplier.Domain.Entities;

public sealed class PriceFromSnapshot
{
    public Guid HotelId { get; set; }
    public Guid DepartureCityId { get; set; }
    public DateOnly WeekStart { get; set; }
    public int NightsBucket { get; set; }
    public decimal PriceRub { get; set; }
    public string MealCode { get; set; } = string.Empty;
    public Guid OperatorId { get; set; }
    public Guid SourceId { get; set; }
    public string OfferRef { get; set; } = string.Empty;
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
