namespace TravelAgency.Supplier.Application.Search;

public sealed record SearchQueryRequest(
    Guid DepartureCityId,
    Guid CountryId,
    IReadOnlyList<Guid>? ResortIds,
    IReadOnlyList<Guid>? HotelIds,
    DateOnly DateFrom,
    DateOnly DateTo,
    int NightsFrom,
    int NightsTo,
    int Adults,
    IReadOnlyList<int>? ChildAges,
    IReadOnlyList<Guid>? Meals,
    int? StarsFrom);

public sealed record SearchStartedDto(Guid SearchId, bool Created);

public sealed record OfferPublicDto(
    Guid OfferId,
    Guid HotelId,
    string HotelName,
    DateOnly DepartureDate,
    int Nights,
    string RoomName,
    string Meal,
    bool FlightIncluded,
    decimal PriceRub,
    string Availability,
    bool InstantConfirm);

public sealed record SearchPageDto(
    int Progress,
    bool Completed,
    IReadOnlyList<OfferPublicDto> Offers,
    string? Cursor);

public sealed record NamedCodeDto(string Code, string Name);

public sealed record StaffVariantDto(
    Guid OfferId,
    decimal PriceRub,
    NamedCodeDto Source,
    NamedCodeDto Operator,
    string SourceOfferRef,
    string? SourceTourUrl);

public sealed record OfferStaffDto(
    Guid OfferId,
    Guid HotelId,
    string HotelName,
    DateOnly DepartureDate,
    int Nights,
    string RoomName,
    string Meal,
    bool FlightIncluded,
    decimal PriceRub,
    string Availability,
    bool InstantConfirm,
    NamedCodeDto Source,
    NamedCodeDto Operator,
    string SourceOfferRef,
    string? SourceTourUrl,
    IReadOnlyList<StaffVariantDto> Variants);

public sealed record FlightDto(
    string Direction,
    string Carrier,
    string FlightNumber,
    string FromAirport,
    string ToAirport,
    DateTime DepartsAtLocal,
    DateTime ArrivesAtLocal);

public sealed record SurchargeDto(string Name, decimal Amount, string Currency);

public sealed record ActualizeDto(
    string Status,
    decimal? PriceRub,
    IReadOnlyList<FlightDto> Flights,
    IReadOnlyList<SurchargeDto> Surcharges,
    string Availability,
    string? FlightAvailability = null);
