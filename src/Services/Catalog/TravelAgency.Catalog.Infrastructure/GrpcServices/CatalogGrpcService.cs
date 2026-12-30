using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using TravelAgency.Catalog.Application.Time;
using TravelAgency.Catalog.Domain.Entities;
using TravelAgency.Catalog.Domain.Enums;
using TravelAgency.Catalog.Infrastructure.Persistence;
using TravelAgency.Contracts.Grpc.Catalog;

namespace TravelAgency.Catalog.Infrastructure.GrpcServices;

public class CatalogGrpcService : CatalogService.CatalogServiceBase
{
    public const int MaxBatchSize = 100;

    private readonly CatalogDbContext _db;
    private readonly ICatalogClock _clock;
    private readonly TimeProvider _time;

    public CatalogGrpcService(CatalogDbContext db, ICatalogClock clock, TimeProvider time)
    {
        _db = db;
        _clock = clock;
        _time = time;
    }

    public override async Task<TourSnapshotResponse> GetTourSnapshot(
        GetTourSnapshotRequest request, ServerCallContext context)
    {
        return await SnapshotAsync(request, context, status => status == TourStatus.Published);
    }

    public override Task<TourSnapshotResponse> GetTourSnapshotForExistingBooking(
        GetTourSnapshotRequest request, ServerCallContext context)
    {
        return SnapshotAsync(
            request,
            context,
            status => status is TourStatus.Published or TourStatus.Unpublished);
    }

    public override async Task<GetTourSnapshotsForExistingBookingsResponse> GetTourSnapshotsForExistingBookings(
        GetTourSnapshotsForExistingBookingsRequest request,
        ServerCallContext context)
    {
        if (request.TourIds.Count > MaxBatchSize)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "At most 100 tour ids."));

        var response = new GetTourSnapshotsForExistingBookingsResponse();
        foreach (var tourId in request.TourIds)
        {
            var snapshot = await SnapshotAsync(
                new GetTourSnapshotRequest { TourId = tourId },
                context,
                status => status is TourStatus.Published or TourStatus.Unpublished);
            if (snapshot.Found)
                response.Snapshots.Add(snapshot);
        }

        return response;
    }

    private async Task<TourSnapshotResponse> SnapshotAsync(
        GetTourSnapshotRequest request,
        ServerCallContext context,
        Func<TourStatus, bool> statusAllowed)
    {
        if (!Guid.TryParse(request.TourId, out var tourId))
            return new TourSnapshotResponse { Found = false };

        var now = _time.GetUtcNow().UtcDateTime;
        var tour = await _db.Tours
            .Include(t => t.Offers)
            .FirstOrDefaultAsync(t => t.Id == tourId, context.CancellationToken);

        if (tour == null || !statusAllowed(tour.Status))
            return new TourSnapshotResponse { Found = false };

        var activePrice = tour.Offers
            .Where(p => p.ValidFrom <= now && p.ValidTo >= now)
            .OrderBy(p => p.PricePerPerson)
            .FirstOrDefault();

        // Fallback: if no price in current date range, use minimum price from any offer.
        // Поля снимка не переименовываются: контракт catalog.proto с Booking остаётся прежним.
        // Строка времени — round-trip "O" от текущего UTC. Timestamp — отдельно, #55.
        var priceToUse = activePrice ?? tour.Offers.OrderBy(p => p.PricePerPerson).FirstOrDefault();
        var (start, end, nights) = DatesOf(tour);

        return new TourSnapshotResponse
        {
            TourId = tour.Id.ToString(),
            Title = tour.Title,
            Description = tour.Description,
            Price = (double)(priceToUse?.PricePerPerson ?? 0),
            Currency = priceToUse?.Currency ?? "USD",
            DurationDays = tour.DurationDays,
            SnapshotTakenAt = now.ToString("O"),
            Found = true,
            Country = tour.Country ?? string.Empty,
            StartDate = start?.ToString("yyyy-MM-dd") ?? string.Empty,
            EndDate = end?.ToString("yyyy-MM-dd") ?? string.Empty,
            Nights = nights
        };
    }

    private (DateOnly? Start, DateOnly? End, int Nights) DatesOf(Tour tour)
    {
        var today = _clock.Today();
        var upcoming = tour.Offers
            .Select(offer => offer.DepartureDate)
            .Where(date => date >= today)
            .OrderBy(date => date)
            .Cast<DateOnly?>()
            .FirstOrDefault();
        var start = upcoming ?? tour.Offers.Select(offer => offer.DepartureDate).OrderBy(date => date).Cast<DateOnly?>().FirstOrDefault();
        if (start is null)
            return (null, null, tour.DurationDays);

        var nights = tour.DurationDays;
        var end = start.Value.AddDays(Math.Max(tour.DurationDays, 0));
        return (start, end, nights);
    }
}
