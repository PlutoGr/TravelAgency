namespace TravelAgency.Chat.Application.Abstractions;

public enum RemoteCallStatus
{
    Ok,
    Unavailable
}

public sealed record RemoteList<T>(RemoteCallStatus Status, IReadOnlyList<T> Items)
{
    public static RemoteList<T> Ok(IReadOnlyList<T> items) => new(RemoteCallStatus.Ok, items);

    public static RemoteList<T> Unavailable() => new(RemoteCallStatus.Unavailable, []);
}

public sealed record ClientBookingSnapshot(
    Guid BookingId,
    Guid ClientId,
    string Status,
    Guid? AssignedManagerId,
    DateTime CreatedAtUtc);

public enum BookingClientStatus
{
    Found,
    NotFound,
    Unavailable
}

public sealed record BookingClientLink(BookingClientStatus Status, Guid? ClientId);
