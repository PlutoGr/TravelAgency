namespace TravelAgency.Booking.Application.Abstractions;

public interface ISupplierGrpcClient
{
    Task<OfferSnapshotResult> GetOfferSnapshotAsync(
        Guid offerId,
        bool actualize,
        int adults,
        IReadOnlyList<int> childAges,
        CancellationToken ct = default);

    Task<IReadOnlyList<OfferHotelData>> GetHotelSummariesAsync(
        IReadOnlyCollection<Guid> hotelIds,
        CancellationToken ct = default);
}

public enum OfferSnapshotStatus
{
    Ok,
    NotFound,
    Expired,
    NotAvailable
}

public sealed record OfferSnapshotResult(OfferSnapshotStatus Status, OfferSnapshotData? Snapshot)
{
    public static OfferSnapshotResult Ok(OfferSnapshotData snapshot) => new(OfferSnapshotStatus.Ok, snapshot);
    public static OfferSnapshotResult NotFound() => new(OfferSnapshotStatus.NotFound, null);
    public static OfferSnapshotResult Expired() => new(OfferSnapshotStatus.Expired, null);
    public static OfferSnapshotResult NotAvailable(OfferSnapshotData? snapshot) =>
        new(OfferSnapshotStatus.NotAvailable, snapshot);
}

public sealed record OfferHotelData(Guid HotelId, string Name, string Country, string Resort, int Stars);

public sealed record OfferFlightData(
    string Direction,
    string Carrier,
    string Number,
    string FromAirport,
    string ToAirport,
    string DepartsAtLocal,
    string ArrivesAtLocal);

public sealed record OfferSurchargeData(string Name, string AmountRub);

public sealed record OfferStaffData(
    string SourceCode,
    string SourceName,
    string OperatorCode,
    string OperatorName,
    string SourceOfferRef,
    string? SourceTourUrl);

public sealed record OfferSnapshotData(
    int SchemaVersion,
    Guid OfferId,
    OfferHotelData Hotel,
    string DepartureCity,
    DateOnly DepartureDate,
    DateOnly ReturnDate,
    int Nights,
    int Adults,
    IReadOnlyList<int> ChildAges,
    string RoomName,
    string MealCode,
    string MealName,
    bool FlightIncluded,
    IReadOnlyList<OfferFlightData> Flights,
    string PriceRub,
    string? PriceOriginal,
    string? CurrencyOriginal,
    IReadOnlyList<OfferSurchargeData> Surcharges,
    string HotelAvailability,
    string FlightAvailability,
    bool InstantConfirm,
    bool PriceConfirmed,
    string ReceivedAt,
    string? ActualizedAt,
    OfferStaffData Staff);
