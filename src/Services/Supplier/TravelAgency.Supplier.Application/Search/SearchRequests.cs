using MediatR;

namespace TravelAgency.Supplier.Application.Search;

public sealed record StartSearchCommand(SearchQueryRequest Query) : IRequest<SearchStartedDto>;

public sealed record GetSearchQuery(Guid SearchId, string? After) : IRequest<SearchPageDto>;

public sealed record GetStaffOfferQuery(Guid OfferId) : IRequest<OfferStaffDto>;

public sealed record ActualizeOfferCommand(Guid OfferId) : IRequest<ActualizeDto>;

public interface ISearchService
{
    Task<SearchStartedDto> StartAsync(SearchQueryRequest query, CancellationToken cancellationToken);
    Task<SearchPageDto> GetPageAsync(Guid searchId, string? after, CancellationToken cancellationToken);
    Task<OfferStaffDto> GetStaffOfferAsync(Guid offerId, CancellationToken cancellationToken);
    Task<ActualizeDto> ActualizeAsync(Guid offerId, Guid userId, CancellationToken cancellationToken);
    Task<OfferSnapshotLookup> GetOfferSnapshotAsync(
        Guid offerId,
        bool actualize,
        int adults,
        IReadOnlyList<int> childAges,
        CancellationToken cancellationToken,
        Guid? userId = null);
    Task<IReadOnlyList<HotelSummaryLookup>> GetHotelSummariesAsync(
        IReadOnlyList<Guid> hotelIds,
        CancellationToken cancellationToken);
}

public enum OfferSnapshotLookupStatus
{
    Ok,
    NotFound,
    Expired,
    NotAvailable
}

public sealed record OfferSnapshotLookup(OfferSnapshotLookupStatus Status, OfferSnapshotData? Snapshot);

public sealed record HotelSummaryLookup(Guid HotelId, string Name, string Country, string Resort, int Stars);

public sealed record OfferSnapshotData(
    int SchemaVersion,
    Guid OfferId,
    HotelSummaryLookup Hotel,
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
    IReadOnlyList<FlightDto> Flights,
    string PriceRub,
    string? PriceOriginal,
    string? CurrencyOriginal,
    IReadOnlyList<SurchargeDto> Surcharges,
    string HotelAvailability,
    string FlightAvailability,
    bool InstantConfirm,
    bool PriceConfirmed,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? ActualizedAt,
    NamedCodeDto Source,
    NamedCodeDto Operator,
    string SourceOfferRef,
    string? SourceTourUrl);
