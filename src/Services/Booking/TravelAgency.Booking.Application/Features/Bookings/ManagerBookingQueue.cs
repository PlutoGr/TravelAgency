using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Domain.Interfaces;

namespace TravelAgency.Booking.Application.Features.Bookings;

public interface IManagerBookingQueue
{
    Task<int> CountUnfinishedByManagerAsync(Guid managerId, CancellationToken cancellationToken = default);

    Task<int> ReturnToQueueAsync(
        Guid managerId,
        Guid operationId,
        Guid changedByUserId,
        CancellationToken cancellationToken = default);

    Task<int> CountUnfinishedQueueAsync(CancellationToken cancellationToken = default);
}

public sealed class ManagerBookingQueue(
    IBookingRepository bookingRepository,
    IManagerBookingReturnStore returnStore,
    IOutboxMessageRepository outboxRepository,
    IUnitOfWork unitOfWork) : IManagerBookingQueue
{
    public Task<int> CountUnfinishedByManagerAsync(Guid managerId, CancellationToken cancellationToken = default) =>
        bookingRepository.CountUnfinishedByManagerAsync(managerId, cancellationToken);

    public Task<int> CountUnfinishedQueueAsync(CancellationToken cancellationToken = default) =>
        bookingRepository.CountUnfinishedQueueAsync(cancellationToken);

    public async Task<int> ReturnToQueueAsync(
        Guid managerId,
        Guid operationId,
        Guid changedByUserId,
        CancellationToken cancellationToken = default)
    {
        var existing = await returnStore.GetAsync(operationId, cancellationToken);
        if (existing is not null)
        {
            if (existing.ManagerId != managerId)
                throw new InvalidOperationException("operation_id belongs to another manager.");

            return existing.ReturnedCount;
        }

        var bookings = await bookingRepository.ListUnfinishedByManagerAsync(managerId, cancellationToken);
        var returned = 0;
        foreach (var booking in bookings)
        {
            var previousManagerId = booking.AssignedManagerId;
            if (!booking.ReturnToQueue(changedByUserId))
                continue;

            returned++;
            outboxRepository.Stage(BookingManagerAssigned.CreateMessage(
                booking.Id,
                previousManagerId,
                null,
                changedByUserId));
        }

        returnStore.Stage(Domain.Entities.ManagerBookingReturn.Create(operationId, managerId, returned));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return returned;
    }
}
