using TravelAgency.Booking.Domain.Entities;

namespace TravelAgency.Booking.Domain.Interfaces;

public interface IOutboxMessageRepository
{
    Task<IReadOnlyList<OutboxMessage>> GetPendingAsync(int batchSize, CancellationToken ct = default);

    /// <summary>
    /// Ближайшие ожидающие события указанных типов, по времени создания.
    /// События других типов не читаются. Время следующей попытки здесь не отсекает строку:
    /// отправитель останавливает проход на первой ещё не подошедшей, чтобы не обогнать её.
    /// </summary>
    Task<IReadOnlyList<OutboxMessage>> GetPendingByTypesAsync(
        IReadOnlyCollection<string> eventTypes,
        int batchSize,
        CancellationToken ct = default);

    void Stage(OutboxMessage message);
}
