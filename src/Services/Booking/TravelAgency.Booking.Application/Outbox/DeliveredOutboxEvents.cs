namespace TravelAgency.Booking.Application.Outbox;

public static class DeliveredOutboxEvents
{
    public static readonly IReadOnlyList<string> Types = [BookingCreatedPayloadEvent];

    public const string BookingCreatedPayloadEvent = "BookingCreated";
}
