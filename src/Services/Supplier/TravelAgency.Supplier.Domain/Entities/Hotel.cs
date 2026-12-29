namespace TravelAgency.Supplier.Domain.Entities;

public sealed class Hotel
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public Guid CountryId { get; set; }
    public Guid ResortId { get; set; }
    public int? Stars { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
}
