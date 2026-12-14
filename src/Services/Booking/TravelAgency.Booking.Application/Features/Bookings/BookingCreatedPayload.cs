using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using TravelAgency.Booking.Domain.Entities;

namespace TravelAgency.Booking.Application.Features.Bookings;

public static class BookingCreatedPayload
{
    public const string EventType = "BookingCreated";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Serialize(Domain.Entities.Booking booking)
    {
        var createdAt = booking.CreatedAt.Kind == DateTimeKind.Utc
            ? booking.CreatedAt
            : DateTime.SpecifyKind(booking.CreatedAt, DateTimeKind.Utc);

        return JsonSerializer.Serialize(new Body(
            booking.Id,
            booking.ClientId,
            booking.TourId,
            booking.TourTitleSnapshot ?? string.Empty,
            booking.TourDurationDaysSnapshot ?? 0,
            createdAt), Json);
    }

    public static Body Read(string payload)
    {
        try
        {
            var body = JsonSerializer.Deserialize<Body>(payload, Json);
            if (body is null || body.BookingId == Guid.Empty || body.ClientId == Guid.Empty)
                throw new InvalidOutboxPayloadException("В событии нет заявки или клиента.");

            return body with
            {
                CreatedAt = body.CreatedAt.Kind == DateTimeKind.Utc
                    ? body.CreatedAt
                    : DateTime.SpecifyKind(body.CreatedAt, DateTimeKind.Utc)
            };
        }
        catch (JsonException exception)
        {
            throw new InvalidOutboxPayloadException("Данные события не читаются.", exception);
        }
    }

    public static string EventKey(Guid bookingId) => $"booking-created:{bookingId:D}";

    public static string OccurredAt(DateTime createdAtUtc) =>
        createdAtUtc.ToString("o", CultureInfo.InvariantCulture);

    public static string DataJson(Body body) =>
        JsonSerializer.Serialize(new
        {
            tourId = body.TourId,
            tourTitle = body.TourTitle,
            durationDays = body.DurationDays,
            createdAt = body.CreatedAt.Kind == DateTimeKind.Utc
                ? body.CreatedAt
                : DateTime.SpecifyKind(body.CreatedAt, DateTimeKind.Utc)
        }, Json);

    public sealed record Body(
        Guid BookingId,
        Guid ClientId,
        Guid TourId,
        string TourTitle,
        int DurationDays,
        DateTime CreatedAt);
}

public sealed class InvalidOutboxPayloadException : Exception
{
    public InvalidOutboxPayloadException(string message) : base(message) { }

    public InvalidOutboxPayloadException(string message, Exception inner) : base(message, inner) { }
}
