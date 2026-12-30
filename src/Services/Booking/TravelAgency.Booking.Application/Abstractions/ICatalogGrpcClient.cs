using TravelAgency.Booking.Application.DTOs;

namespace TravelAgency.Booking.Application.Abstractions;

public interface ICatalogGrpcClient
{
    Task<BookingTourSnapshotDto> GetTourSnapshotAsync(Guid tourId, CancellationToken ct = default);

    /// <summary>
    /// Снимок для уже существующей заявки. Снятый с публикации тур тоже возвращается.
    /// Если тур недоступен, клиент бросает <c>TourUnavailableException</c>.
    /// </summary>
    Task<BookingTourSnapshotDto> GetTourSnapshotForExistingBookingAsync(Guid tourId, CancellationToken ct = default);

    /// <summary>
    /// Пакет снимков для уже существующих заявок. Не больше 100 id.
    /// Недоступный тур в ответе отсутствует.
    /// </summary>
    Task<IReadOnlyList<BookingTourSnapshotDto>> GetTourSnapshotsForExistingBookingsAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken ct = default);
}
