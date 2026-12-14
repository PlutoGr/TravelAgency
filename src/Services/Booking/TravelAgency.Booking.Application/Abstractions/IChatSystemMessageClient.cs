namespace TravelAgency.Booking.Application.Abstractions;

public sealed record SystemMessageRequest(
    Guid ClientId,
    string EventKey,
    string EventType,
    Guid BookingId,
    string DataJson,
    DateTime OccurredAt);

public sealed record SystemMessageAck(bool Created);

public interface IChatSystemMessageClient
{
    Task<SystemMessageAck> AppendAsync(SystemMessageRequest request, CancellationToken ct = default);
}
