using TravelAgency.Booking.Domain.Models;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.Domain.Interfaces;

public interface IBookingRepository
{
    Task<BookingEntity?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<BookingEntity>> GetByClientIdAsync(Guid clientId, CancellationToken ct = default);
    Task<IReadOnlyList<BookingEntity>> GetAllForManagersAsync(CancellationToken ct = default);

    /// <summary>Клиенты, у которых есть заявка с этим ответственным, в любом статусе, без повторов.</summary>
    Task<IReadOnlyList<Guid>> ListClientIdsByManagerAsync(Guid managerId, CancellationToken ct = default);

    /// <summary>Заявки перечисленных клиентов. Пустой набор на входе даёт пустой ответ.</summary>
    Task<IReadOnlyList<BookingClientView>> ListClientBookingsAsync(
        IReadOnlyCollection<Guid> clientIds,
        CancellationToken ct = default);

    /// <summary>
    /// Ответственный по последней заявке клиента, у которой он назначен.
    /// Учитываются отменённые и завершённые заявки.
    /// </summary>
    Task<Guid?> GetPreferredManagerIdAsync(Guid clientId, CancellationToken ct = default);

    /// <summary>Незавершённые заявки менеджера: New, InProgress, ProposalSent, Confirmed.</summary>
    Task<IReadOnlyList<BookingEntity>> ListUnfinishedByManagerAsync(Guid managerId, CancellationToken ct = default);

    Task<int> CountUnfinishedByManagerAsync(Guid managerId, CancellationToken ct = default);

    /// <summary>Незавершённые заявки без ответственного.</summary>
    Task<int> CountUnfinishedQueueAsync(CancellationToken ct = default);

    void Stage(BookingEntity booking);
}
