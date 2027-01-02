namespace TravelAgency.Supplier.Domain.Entities;

public sealed class HotelMapping
{
    public Guid Id { get; set; }
    public Guid SourceId { get; set; }
    public string SourceHotelCode { get; set; } = string.Empty;
    public Guid? HotelId { get; set; }
    public Guid? CandidateHotelId { get; set; }
    public double? Score { get; set; }
    public string State { get; set; } = string.Empty;
    public string Raw { get; set; } = "{}";
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? Description { get; set; }
    public double? DetailsLatitude { get; set; }
    public double? DetailsLongitude { get; set; }
    public string? RoomTypes { get; set; }
}
