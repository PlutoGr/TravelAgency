namespace TravelAgency.Booking.Domain.Entities;

public class BookingOfferSnapshot
{
    public Guid BookingId { get; private set; }
    public int SchemaVersion { get; private set; }
    public string PublicJson { get; private set; } = "{}";
    public string StaffJson { get; private set; } = "{}";
    public bool PriceConfirmed { get; private set; }
    public DateTime? ActualizedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public int Nights { get; private set; }

    private BookingOfferSnapshot() { }

    public static BookingOfferSnapshot Create(
        Guid bookingId,
        int schemaVersion,
        string publicJson,
        string staffJson,
        bool priceConfirmed,
        DateTime? actualizedAt,
        DateTime createdAt,
        string title,
        int nights)
    {
        return new BookingOfferSnapshot
        {
            BookingId = bookingId,
            SchemaVersion = schemaVersion,
            PublicJson = publicJson,
            StaffJson = staffJson,
            PriceConfirmed = priceConfirmed,
            ActualizedAt = actualizedAt,
            CreatedAt = createdAt,
            Title = title,
            Nights = nights
        };
    }
}

public static class SubjectKinds
{
    public const string Tour = "tour";
    public const string Offer = "offer";
}
