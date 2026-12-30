namespace TravelAgency.Booking.Domain.Entities;

/// <summary>
/// Снимок предмета заявки на тур: название, даты, ночи, страна и данные для предложения менеджера.
/// Повторная запись не перезаписывает уже сохранённую строку.
/// </summary>
public class BookingSubjectSnapshot
{
    public const string TourRemovedText = "тур снят с продажи";

    public Guid BookingId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public DateOnly? StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public int? Nights { get; private set; }
    public string? Country { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public decimal Price { get; private set; }
    public string Currency { get; private set; } = "USD";
    public int DurationDays { get; private set; }
    public bool TourRemoved { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private BookingSubjectSnapshot() { }

    public static BookingSubjectSnapshot Create(
        Guid bookingId,
        string title,
        DateOnly? startDate,
        DateOnly? endDate,
        int? nights,
        string? country,
        string description,
        decimal price,
        string currency,
        int durationDays,
        DateTime createdAt)
    {
        var storedTitle = string.IsNullOrWhiteSpace(title) ? string.Empty : title.Trim();
        if (storedTitle.Length > Booking.MaxTourTitleSnapshotLength)
            storedTitle = storedTitle[..Booking.MaxTourTitleSnapshotLength];

        return new BookingSubjectSnapshot
        {
            BookingId = bookingId,
            Title = storedTitle,
            StartDate = startDate,
            EndDate = endDate,
            Nights = nights,
            Country = string.IsNullOrWhiteSpace(country) ? null : country.Trim(),
            Description = description ?? string.Empty,
            Price = price,
            Currency = string.IsNullOrWhiteSpace(currency) ? "USD" : currency.Trim(),
            DurationDays = durationDays < 0 ? 0 : durationDays,
            TourRemoved = false,
            CreatedAt = createdAt
        };
    }

    public void MarkTourRemoved() => TourRemoved = true;
}
