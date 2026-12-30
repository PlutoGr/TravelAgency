namespace TravelAgency.Catalog.Application.Abstractions;

public interface IBookingCleanupClient
{
    Task<(int BookingCount, int FavoriteCount)> CountLinksAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken = default);

    Task<(bool Complete, int MissingCount, string Reason)> CheckSnapshotsAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken = default);

    Task CompleteAsync(
        IReadOnlyCollection<Guid> tourIds,
        CancellationToken cancellationToken = default);
}

public sealed class BookingCleanupUnavailableException : Exception
{
    public BookingCleanupUnavailableException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}
