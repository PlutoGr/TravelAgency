using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Domain.Exceptions;

namespace TravelAgency.Booking.Domain.Entities;

public class OutboxMessage
{
    public const int MaxLastErrorLength = 2000;

    public Guid Id { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public string Payload { get; private set; } = string.Empty;
    public OutboxMessageStatus Status { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? ProcessedAt { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTime? NextAttemptAt { get; private set; }
    public string? LastError { get; private set; }

    private OutboxMessage() { }

    public static OutboxMessage Create(string eventType, string payload, DateTime? createdAtUtc = null)
    {
        return new OutboxMessage
        {
            Id = Guid.NewGuid(),
            EventType = eventType,
            Payload = payload,
            Status = OutboxMessageStatus.Pending,
            CreatedAt = createdAtUtc is DateTime created ? AsUtc(created) : DateTime.UtcNow
        };
    }

    public void MarkProcessed()
    {
        Status = OutboxMessageStatus.Processed;
        ProcessedAt = DateTime.UtcNow;
    }

    public void MarkFailed()
    {
        Status = OutboxMessageStatus.Failed;
        ProcessedAt = DateTime.UtcNow;
    }

    public void Complete(DateTime utcNow)
    {
        Status = OutboxMessageStatus.Processed;
        ProcessedAt = AsUtc(utcNow);
    }

    public void Fail(DateTime utcNow, string error)
    {
        Status = OutboxMessageStatus.Failed;
        ProcessedAt = AsUtc(utcNow);
        AttemptCount++;
        LastError = TrimError(error);
    }

    public void Defer(DateTime utcNow, TimeSpan delay)
    {
        if (delay < TimeSpan.Zero)
            throw new BookingDomainException("Retry delay must not be negative.");

        AttemptCount++;
        NextAttemptAt = AsUtc(utcNow).Add(delay);
    }

    private static string TrimError(string error)
    {
        if (string.IsNullOrWhiteSpace(error))
            return "Ошибка доставки.";

        var trimmed = error.Trim();
        return trimmed.Length <= MaxLastErrorLength ? trimmed : trimmed[..MaxLastErrorLength];
    }

    private static DateTime AsUtc(DateTime value)
    {
        if (value.Kind == DateTimeKind.Utc)
            return value;

        throw new BookingDomainException("Time must be UTC.");
    }
}
