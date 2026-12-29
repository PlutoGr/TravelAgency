using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using TravelAgency.Booking.Application.Mapping;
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
        var subject = BookingMapper.SubjectOf(booking);

        return JsonSerializer.Serialize(new Body(
            booking.Id,
            booking.ClientId,
            booking.TourId ?? Guid.Empty,
            subject.Title,
            subject.Nights ?? booking.TourDurationDaysSnapshot ?? 0,
            createdAt,
            subject.Kind,
            subject.Title,
            subject.StartDate,
            subject.EndDate,
            subject.Nights), Json);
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
            tourTitle = string.IsNullOrWhiteSpace(body.SubjectTitle) ? body.TourTitle : body.SubjectTitle,
            durationDays = body.Nights ?? body.DurationDays,
            createdAt = body.CreatedAt.Kind == DateTimeKind.Utc
                ? body.CreatedAt
                : DateTime.SpecifyKind(body.CreatedAt, DateTimeKind.Utc),
            subjectKind = body.SubjectKind,
            subjectTitle = body.SubjectTitle,
            startDate = body.StartDate,
            endDate = body.EndDate,
            nights = body.Nights
        }, Json);

    public sealed record Body(
        Guid BookingId,
        Guid ClientId,
        Guid TourId,
        string TourTitle,
        int DurationDays,
        DateTime CreatedAt,
        string? SubjectKind = null,
        string? SubjectTitle = null,
        DateOnly? StartDate = null,
        DateOnly? EndDate = null,
        int? Nights = null);
}

public sealed class InvalidOutboxPayloadException : Exception
{
    public InvalidOutboxPayloadException(string message) : base(message) { }

    public InvalidOutboxPayloadException(string message, Exception inner) : base(message, inner) { }
}
