namespace TravelAgency.Booking.Application.Outbox;

public sealed class ChatDeliveryException : Exception
{
    public ChatDeliveryException(string message, bool transient, Exception? inner = null)
        : base(message, inner)
    {
        Transient = transient;
    }

    public bool Transient { get; }
}
