using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Application.Hotels;

public sealed record StoredHotelDetails(
    Guid SourceId,
    int Priority,
    string? Description,
    double? Latitude,
    double? Longitude,
    IReadOnlyList<HotelRoomType> RoomTypes,
    IReadOnlyList<string> PhotoUrls);

public interface IHotelDetailsStore
{
    Task SaveAsync(Guid sourceId, string hotelCode, HotelDetails details, CancellationToken cancellationToken);

    Task<StoredHotelDetails?> GetAsync(Guid sourceId, string hotelCode, CancellationToken cancellationToken);

    Task<StoredHotelDetails?> SelectForHotelAsync(Guid hotelId, CancellationToken cancellationToken);
}
