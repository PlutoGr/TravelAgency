using Microsoft.EntityFrameworkCore;
using TravelAgency.Booking.Application.Snapshots;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Infrastructure.Persistence;

namespace TravelAgency.Booking.Infrastructure.Snapshots;

public sealed class TourSubjectSnapshotStore(BookingDbContext db) : ITourSubjectSnapshotStore
{
    public async Task<IReadOnlyList<TourBookingWithoutSnapshot>> ListTourBookingsWithoutSnapshotAsync(
        int take,
        CancellationToken cancellationToken)
    {
        return await db.Bookings
            .AsNoTracking()
            .Where(booking => booking.TourId != null && booking.SubjectSnapshot == null)
            .OrderBy(booking => booking.CreatedAt)
            .ThenBy(booking => booking.Id)
            .Take(take)
            .Select(booking => new TourBookingWithoutSnapshot(booking.Id, booking.TourId))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> TryInsertAsync(BookingSubjectSnapshot snapshot, CancellationToken cancellationToken)
    {
        var exists = await db.BookingSubjectSnapshots
            .AnyAsync(row => row.BookingId == snapshot.BookingId, cancellationToken);
        if (exists)
            return false;

        db.BookingSubjectSnapshots.Add(snapshot);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            db.Entry(snapshot).State = EntityState.Detached;
            return false;
        }
    }
}
