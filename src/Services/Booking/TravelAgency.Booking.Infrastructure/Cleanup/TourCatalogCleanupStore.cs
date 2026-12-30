using Microsoft.EntityFrameworkCore;
using TravelAgency.Booking.Application.Cleanup;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Infrastructure.Persistence;

namespace TravelAgency.Booking.Infrastructure.Cleanup;

public sealed class TourCatalogCleanupStore(BookingDbContext db) : ITourCatalogCleanupStore
{
    public async Task<(int BookingCount, int FavoriteCount)> CountLinksAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken)
    {
        if (tourIds.Count == 0)
            return (0, 0);

        var ids = tourIds.ToArray();
        var bookings = await db.Bookings.CountAsync(
            booking => booking.TourId != null && ids.Contains(booking.TourId.Value),
            cancellationToken);
        var favorites = await db.Favorites.CountAsync(
            favorite => favorite.TourId != null && ids.Contains(favorite.TourId.Value),
            cancellationToken);
        return (bookings, favorites);
    }

    public async Task<(bool Complete, int MissingCount, string Reason)> CheckSnapshotsAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken)
    {
        if (tourIds.Count == 0)
            return (true, 0, string.Empty);

        var ids = tourIds.ToArray();
        var missing = await db.Bookings.CountAsync(
            booking => booking.TourId != null
                && ids.Contains(booking.TourId.Value)
                && booking.SubjectSnapshot == null,
            cancellationToken);

        if (missing == 0)
            return (true, 0, string.Empty);

        return (false, missing, $"у {missing} заявок нет снимка предмета");
    }

    public async Task<(int FavoritesRemoved, int BookingsMarked)> CompleteAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken)
    {
        if (tourIds.Count == 0)
            return (0, 0);

        var ids = tourIds.ToArray();
        var favorites = await db.Favorites
            .Where(favorite => favorite.HotelId == null
                && favorite.TourId != null
                && ids.Contains(favorite.TourId.Value))
            .ToListAsync(cancellationToken);
        db.Favorites.RemoveRange(favorites);

        var snapshots = await db.BookingSubjectSnapshots
            .Where(snapshot => db.Bookings.Any(booking =>
                booking.Id == snapshot.BookingId
                && booking.TourId != null
                && ids.Contains(booking.TourId.Value)))
            .ToListAsync(cancellationToken);

        var marked = 0;
        foreach (var snapshot in snapshots)
        {
            if (snapshot.TourRemoved)
                continue;
            snapshot.MarkTourRemoved();
            marked++;
        }

        await db.SaveChangesAsync(cancellationToken);
        return (favorites.Count, marked);
    }
}
