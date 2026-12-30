using TravelAgency.Booking.Domain.Entities;

namespace TravelAgency.Booking.Application.Cleanup;

public interface ITourCatalogCleanupStore
{
    Task<(int BookingCount, int FavoriteCount)> CountLinksAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken);

    Task<(bool Complete, int MissingCount, string Reason)> CheckSnapshotsAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken);

    Task<(int FavoritesRemoved, int BookingsMarked)> CompleteAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken);
}
