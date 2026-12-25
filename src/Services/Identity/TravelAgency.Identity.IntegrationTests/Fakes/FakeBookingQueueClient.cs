using TravelAgency.Identity.Application.Abstractions;

namespace TravelAgency.Identity.IntegrationTests.Fakes;

public sealed class FakeBookingQueueClient : IBookingQueueClient
{
    public bool Available { get; set; } = true;

    public int UnfinishedByManager { get; set; }

    public int UnfinishedQueue { get; set; }

    public int ReturnCount { get; set; }

    public List<(Guid ManagerId, Guid OperationId, Guid ChangedBy)> Returns { get; } = [];

    private readonly Dictionary<Guid, int> _journal = [];

    public void Reset()
    {
        Available = true;
        UnfinishedByManager = 0;
        UnfinishedQueue = 0;
        ReturnCount = 0;
        Returns.Clear();
        _journal.Clear();
    }

    public Task<BookingCountRead> CountUnfinishedByManagerAsync(
        Guid managerId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Available ? BookingCountRead.Ok(UnfinishedByManager) : BookingCountRead.Unavailable());

    public Task<BookingReturnRead> ReturnManagerBookingsAsync(
        Guid managerId,
        Guid operationId,
        Guid changedByUserId,
        CancellationToken cancellationToken = default)
    {
        Returns.Add((managerId, operationId, changedByUserId));
        if (!Available)
            return Task.FromResult(BookingReturnRead.Unavailable());

        if (_journal.TryGetValue(operationId, out var stored))
            return Task.FromResult(BookingReturnRead.Ok(stored));

        _journal[operationId] = ReturnCount;
        UnfinishedByManager = 0;
        return Task.FromResult(BookingReturnRead.Ok(ReturnCount));
    }

    public Task<BookingCountRead> CountUnfinishedQueueAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Available ? BookingCountRead.Ok(UnfinishedQueue) : BookingCountRead.Unavailable());
}
