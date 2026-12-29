namespace TravelAgency.Supplier.Domain.Entities;

public sealed class Resort
{
    public Guid Id { get; set; }
    public Guid CountryId { get; set; }
    public string Name { get; set; } = string.Empty;
}
