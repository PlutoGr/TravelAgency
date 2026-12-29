namespace TravelAgency.Supplier.Application.PriceFrom;

public sealed record PriceFromWrite(
    Guid HotelId,
    Guid DepartureCityId,
    DateOnly WeekStart,
    int NightsBucket,
    decimal PriceRub,
    string MealCode,
    Guid OperatorId,
    Guid SourceId,
    string OfferRef,
    DateTimeOffset ReceivedAt);

public sealed record PriceFromOfferInput(
    Guid SourceId,
    Guid DepartureCityId,
    string HotelCode,
    string OperatorCode,
    string MealCode,
    string OfferRef,
    DateOnly DepartureDate,
    int Nights,
    int Adults,
    IReadOnlyList<int> ChildAges,
    decimal Price,
    string Currency,
    decimal? PriceRub);

public sealed record HotelListQuery(
    Guid CountryId,
    Guid? ResortId,
    Guid DepartureCityId,
    DateOnly? WeekFrom,
    int? NightsBucket,
    int? Stars,
    int Page,
    int PageSize);

public sealed record PriceFromPublicDto(
    decimal AmountRub,
    string Meal,
    DateOnly Week,
    int NightsBucket,
    DateTimeOffset ReceivedAt);

public sealed record HotelListItemDto(
    Guid HotelId,
    string Name,
    string Resort,
    int? Stars,
    PriceFromPublicDto? PriceFrom);

public sealed record HotelListDto(
    IReadOnlyList<HotelListItemDto> Items,
    int Total,
    int Page,
    int PageSize);

public sealed record HotelWeekPriceDto(
    DateOnly Week,
    Guid DepartureCityId,
    int NightsBucket,
    decimal AmountRub,
    string Meal,
    DateTimeOffset ReceivedAt);

public sealed record HotelCardDto(
    Guid HotelId,
    string Name,
    string Country,
    string Resort,
    int? Stars,
    IReadOnlyList<HotelWeekPriceDto> Weeks);

public sealed record PriceFromCollectResult(int ItemsIn, int ItemsUpserted, int RequestsUsed);

public interface IPriceFromWriter
{
    Task<int> UpsertAsync(IReadOnlyList<PriceFromWrite> rows, CancellationToken cancellationToken);

    Task<int> UpsertOffersAsync(IReadOnlyList<PriceFromOfferInput> offers, CancellationToken cancellationToken);
}

public interface IHotelCatalog
{
    Task<HotelListDto> ListAsync(HotelListQuery query, CancellationToken cancellationToken);

    Task<HotelCardDto> GetAsync(Guid hotelId, Guid? departureCityId, CancellationToken cancellationToken);
}

public interface IPriceFromCollector
{
    Task<PriceFromCollectResult> CollectPriceFromAsync(Guid sourceId, CancellationToken cancellationToken);

    Task<PriceFromCollectResult> CollectHotOffersAsync(Guid sourceId, CancellationToken cancellationToken);
}
