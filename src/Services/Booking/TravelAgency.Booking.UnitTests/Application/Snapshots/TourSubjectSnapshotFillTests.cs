using Microsoft.Extensions.Logging.Abstractions;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.Snapshots;
using TravelAgency.Booking.Domain.Entities;

namespace TravelAgency.Booking.UnitTests.Application.Snapshots;

public class TourSubjectSnapshotFillTests
{
    [Fact]
    public async Task Fill_SkipsFailedInsertBatch_AndWritesNewerBooking()
    {
        var failedTour = Guid.NewGuid();
        var liveTour = Guid.NewGuid();
        var failed = Enumerable.Range(0, TourSubjectSnapshotFill.BatchSize)
            .Select(_ => new TourBookingWithoutSnapshot(Guid.NewGuid(), failedTour))
            .ToList();
        var live = new TourBookingWithoutSnapshot(Guid.NewGuid(), liveTour);
        var store = new RecordingStore([.. failed, live], failed.Select(item => item.Id).ToHashSet());
        var catalog = new Mock<ICatalogGrpcClient>();
        catalog
            .Setup(c => c.GetTourSnapshotsForExistingBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                ids.Select(id => new BookingTourSnapshotDto(id, "Тур", "Описание", 1000m, "RUB", 7, new DateTime(2026, 3, 10, 10, 0, 0, DateTimeKind.Utc))).ToList());

        var fill = new TourSubjectSnapshotFill(
            store,
            catalog.Object,
            TimeProvider.System,
            NullLogger<TourSubjectSnapshotFill>.Instance);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var written = await fill.FillOnceAsync(timeout.Token);

        written.Should().Be(1);
        store.Inserted.Should().Equal(live.Id);
        timeout.IsCancellationRequested.Should().BeFalse();
    }

    private sealed class RecordingStore(
        IReadOnlyList<TourBookingWithoutSnapshot> pending,
        HashSet<Guid> failIds) : ITourSubjectSnapshotStore
    {
        public List<Guid> Inserted { get; } = [];

        public Task<IReadOnlyList<TourBookingWithoutSnapshot>> ListTourBookingsWithoutSnapshotAsync(
            int take,
            IReadOnlySet<Guid> skipBookingIds,
            CancellationToken cancellationToken)
        {
            var rows = pending
                .Where(item => !Inserted.Contains(item.Id) && !skipBookingIds.Contains(item.Id))
                .Take(take)
                .ToList();
            return Task.FromResult<IReadOnlyList<TourBookingWithoutSnapshot>>(rows);
        }

        public Task<bool> TryInsertAsync(BookingSubjectSnapshot snapshot, CancellationToken cancellationToken)
        {
            if (failIds.Contains(snapshot.BookingId))
                return Task.FromResult(false);

            Inserted.Add(snapshot.BookingId);
            return Task.FromResult(true);
        }
    }
}
