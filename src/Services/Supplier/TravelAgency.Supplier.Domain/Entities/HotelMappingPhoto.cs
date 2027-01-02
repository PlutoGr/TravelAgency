namespace TravelAgency.Supplier.Domain.Entities;

/// <summary>Связь фото отеля с сопоставлением источника. Адрес Media заполняется в #598.</summary>
public sealed class HotelMappingPhoto
{
    public Guid Id { get; set; }
    public Guid HotelMappingId { get; set; }
    public string SourceUrl { get; set; } = string.Empty;
    public int Position { get; set; }
    public Guid? MediaFileId { get; set; }
}
