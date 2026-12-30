using Grpc.Core;
using TravelAgency.Catalog.Application.Abstractions;
using TravelAgency.Contracts.Grpc.Booking;
using TravelAgency.Shared.Infrastructure.GrpcServices;

namespace TravelAgency.Catalog.Infrastructure.GrpcClients;

public sealed class BookingCleanupGrpcClient(
    BookingService.BookingServiceClient client,
    IGrpcAuthCallOptionsFactory callOptionsFactory) : IBookingCleanupClient
{
    public async Task<(int BookingCount, int FavoriteCount)> CountLinksAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken = default)
    {
        var request = new CountTourCleanupLinksRequest();
        foreach (var id in tourIds)
            request.TourIds.Add(id.ToString());

        var response = await CallAsync(
            () => client.CountTourCleanupLinksAsync(request, callOptionsFactory.Create(cancellationToken)).ResponseAsync);
        return (response.BookingCount, response.FavoriteCount);
    }

    public async Task<(bool Complete, int MissingCount, string Reason)> CheckSnapshotsAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken = default)
    {
        var request = new CheckTourSubjectSnapshotsRequest();
        foreach (var id in tourIds)
            request.TourIds.Add(id.ToString());

        var response = await CallAsync(
            () => client.CheckTourSubjectSnapshotsAsync(request, callOptionsFactory.Create(cancellationToken)).ResponseAsync);
        return (response.Complete, response.MissingCount, response.Reason);
    }

    public async Task CompleteAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken = default)
    {
        var request = new CompleteTourCatalogCleanupRequest();
        foreach (var id in tourIds)
            request.TourIds.Add(id.ToString());

        await CallAsync(
            () => client.CompleteTourCatalogCleanupAsync(request, callOptionsFactory.Create(cancellationToken)).ResponseAsync);
    }

    private static async Task<T> CallAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (RpcException ex)
        {
            throw new BookingCleanupUnavailableException("Booking недоступен", ex);
        }
    }
}
