using Microsoft.Extensions.Logging;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.Interfaces;

namespace TravelAgency.Booking.Application.Snapshots;

/// <summary>
/// Заполняет booking_subject_snapshots для заявок с tour_id. Повтор ничего не перезаписывает.
/// Если тур нельзя прочитать, заявка остаётся без снимка, причина пишется в журнал.
/// </summary>
public sealed class TourSubjectSnapshotFill(
    ITourSubjectSnapshotStore store,
    ICatalogGrpcClient catalog,
    TimeProvider clock,
    ILogger<TourSubjectSnapshotFill> logger)
{
    public const int BatchSize = 50;

    public async Task<int> FillOnceAsync(CancellationToken cancellationToken)
    {
        var skipped = new HashSet<Guid>();
        var written = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            var pending = await store.ListTourBookingsWithoutSnapshotAsync(BatchSize, skipped, cancellationToken);
            if (pending.Count == 0)
                break;

            var tourIds = pending
                .Where(item => item.TourId is Guid)
                .Select(item => item.TourId!.Value)
                .Distinct()
                .ToArray();

            IReadOnlyList<DTOs.BookingTourSnapshotDto> snapshots;
            try
            {
                snapshots = await catalog.GetTourSnapshotsForExistingBookingsAsync(tourIds, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Не удалось прочитать снимки туров для заполнения booking_subject_snapshots");
                return written;
            }

            var byTour = snapshots.ToDictionary(item => item.TourId);
            var now = clock.GetUtcNow().UtcDateTime;
            var wroteInBatch = 0;

            foreach (var booking in pending)
            {
                if (booking.TourId is not Guid tourId)
                {
                    skipped.Add(booking.Id);
                    continue;
                }

                if (!byTour.TryGetValue(tourId, out var snapshot))
                {
                    skipped.Add(booking.Id);
                    logger.LogWarning(
                        "Снимок предмета не записан: тур {TourId} заявки {BookingId} недоступен в Catalog",
                        tourId,
                        booking.Id);
                    continue;
                }

                var created = await store.TryInsertAsync(
                    BookingSubjectSnapshot.Create(
                        booking.Id,
                        snapshot.Title,
                        snapshot.StartDate,
                        snapshot.EndDate,
                        snapshot.Nights ?? snapshot.DurationDays,
                        snapshot.Country,
                        snapshot.Description,
                        snapshot.Price,
                        snapshot.Currency,
                        snapshot.DurationDays,
                        now),
                    cancellationToken);
                if (created)
                {
                    written++;
                    wroteInBatch++;
                    continue;
                }

                skipped.Add(booking.Id);
                logger.LogWarning(
                    "Снимок предмета не записан для заявки {BookingId}",
                    booking.Id);
            }

            if (wroteInBatch == 0 && pending.Count < BatchSize)
                break;
        }

        return written;
    }
}

public sealed record TourBookingWithoutSnapshot(Guid Id, Guid? TourId);

public interface ITourSubjectSnapshotStore
{
    Task<IReadOnlyList<TourBookingWithoutSnapshot>> ListTourBookingsWithoutSnapshotAsync(
        int take,
        IReadOnlySet<Guid> skipBookingIds,
        CancellationToken cancellationToken);

    Task<bool> TryInsertAsync(BookingSubjectSnapshot snapshot, CancellationToken cancellationToken);
}
