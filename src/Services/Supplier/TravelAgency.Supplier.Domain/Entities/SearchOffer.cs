namespace TravelAgency.Supplier.Domain.Entities;

public sealed class SearchOffer
{
    public Guid OfferId { get; set; }
    public Guid SessionId { get; set; }
    public string MergeKey { get; set; } = string.Empty;
    public string FoldKey { get; set; } = string.Empty;
    public Guid HotelId { get; set; }
    public Guid SourceId { get; set; }
    public Guid OperatorId { get; set; }
    public decimal PriceRub { get; set; }
    public string PublicJson { get; set; } = "{}";
    public string StaffJson { get; set; } = "{}";
    public string? ActualizedJson { get; set; }
    public DateTimeOffset? ActualizedUntil { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public long ArrivalSeq { get; set; }
}
