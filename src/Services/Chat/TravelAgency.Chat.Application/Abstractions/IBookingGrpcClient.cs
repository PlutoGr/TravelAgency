namespace TravelAgency.Chat.Application.Abstractions;

/// <summary>
/// gRPC-клиент Booking: список клиентов менеджера, заявки клиентов и клиент заявки.
/// </summary>
public interface IBookingGrpcClient
{
    /// <summary>Клиенты с заявкой этого менеджера. Unavailable, если Booking не ответил.</summary>
    Task<RemoteList<Guid>> ListManagerClientIdsAsync(Guid managerId, CancellationToken ct = default);

    /// <summary>Заявки нескольких клиентов одним вызовом. Unavailable, если Booking не ответил.</summary>
    Task<RemoteList<ClientBookingSnapshot>> GetClientBookingsAsync(
        IReadOnlyCollection<Guid> clientIds,
        CancellationToken ct = default);

    /// <summary>Клиент заявки с различием «нет заявки» и «Booking недоступен».</summary>
    Task<BookingClientLink> GetBookingClientAsync(Guid bookingId, CancellationToken ct = default);
}
