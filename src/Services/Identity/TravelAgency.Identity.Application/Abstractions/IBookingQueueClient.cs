namespace TravelAgency.Identity.Application.Abstractions;

public sealed record BookingCountRead(bool Available, int Count)
{
    public static BookingCountRead Ok(int count) => new(true, count);

    public static BookingCountRead Unavailable() => new(false, 0);
}

public sealed record BookingReturnRead(bool Available, int ReturnedCount)
{
    public static BookingReturnRead Ok(int returnedCount) => new(true, returnedCount);

    public static BookingReturnRead Unavailable() => new(false, 0);
}

public interface IBookingQueueClient
{
    Task<BookingCountRead> CountUnfinishedByManagerAsync(Guid managerId, CancellationToken cancellationToken = default);

    Task<BookingReturnRead> ReturnManagerBookingsAsync(
        Guid managerId,
        Guid operationId,
        Guid changedByUserId,
        CancellationToken cancellationToken = default);

    Task<BookingCountRead> CountUnfinishedQueueAsync(CancellationToken cancellationToken = default);
}
