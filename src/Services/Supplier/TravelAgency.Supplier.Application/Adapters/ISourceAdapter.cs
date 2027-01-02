namespace TravelAgency.Supplier.Application.Adapters;

/// <summary>
/// Контракт переходника источника. Переходник только переводит формат.
/// Не умеющий метод возвращает <see cref="NotSupportedException"/>; хост сверяется с <see cref="Capabilities"/> и не вызывает его.
/// </summary>
public interface ISourceAdapter
{
    string AdapterType { get; }
    SourceCapabilities Capabilities { get; }

    Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct);
    Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct);
    Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct);
    Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct);
    Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct);
    Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct);
    Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct);
    Task<SourceHealth> CheckHealthAsync(CancellationToken ct);

    /// <summary>Описание, координаты, типы номеров и адреса фото источника.</summary>
    Task<HotelDetails> GetHotelDetailsAsync(string hotelCode, CancellationToken ct)
        => throw new NotSupportedException();

    /// <summary>Данные тура по непрозрачной ссылке источника.</summary>
    Task<TourDetails> GetTourAsync(SourceOfferRef tourRef, CancellationToken ct)
        => throw new NotSupportedException();

    /// <summary>Продолжение поиска. В части 1 хост учитывает вызов, если он произошёл.</summary>
    Task<SearchHandle> ContinueSearchAsync(SearchHandle handle, CancellationToken ct)
        => throw new NotSupportedException();

    /// <summary>Число стартов поиска, которое нужно зарезервировать до обращения к источнику.</summary>
    int EstimateSearchStarts(SourceSearchQuery query) => 1;
}

[Flags]
public enum SourceCapabilities
{
    None = 0,
    Dictionaries = 1,
    Hotels = 2,
    OnlineSearch = 4,
    PriceList = 8,
    Actualize = 16,
    HotOffers = 32,
    HotelDetails = 64,
    TourDetails = 128
}

public enum DictionaryKind { Countries, Resorts, DepartureCities, Meals, Operators, HotelCategories, Currencies }

public sealed record DictionaryItem(string Code, string Name, string? ParentCode, IReadOnlyDictionary<string, string> Extra);
public sealed record DictionaryPage(IReadOnlyList<DictionaryItem> Items, string? NextCursor);

public sealed record SourceHotel(string Code, string Name, string CountryCode, string ResortCode,
    int? Stars, double? Latitude, double? Longitude);
public sealed record HotelPage(IReadOnlyList<SourceHotel> Items, string? NextCursor);

public sealed record HotelRoomType(string Code, string Name);
public sealed record HotelDetails(
    string HotelCode,
    string? Description,
    double? Latitude,
    double? Longitude,
    IReadOnlyList<HotelRoomType> RoomTypes,
    IReadOnlyList<string> PhotoUrls);

public sealed record TourDetails(string TourRef, SourceOffer? Offer, string? Description);

public sealed record SourceSearchQuery(string DepartureCityCode, string CountryCode,
    IReadOnlyList<string> ResortCodes, IReadOnlyList<string> HotelCodes,
    DateOnly DateFrom, DateOnly DateTo, int NightsFrom, int NightsTo,
    int Adults, IReadOnlyList<int> ChildAges, IReadOnlyList<string> MealCodes, int? StarsFrom);
public sealed record SearchHandle(string SourceSearchId, DateTimeOffset StartedAt);
public sealed record SearchPoll(int ProgressPercent, bool Completed, IReadOnlyList<SourceOffer> Offers, string? Cursor);

public sealed record SourceOffer(
    string SourceOfferRef, string OperatorCode, string HotelCode,
    string DepartureCityCode, DateOnly DepartureDate, int Nights,
    int Adults, IReadOnlyList<int> ChildAges,
    string RoomName, string? RoomTypeCode, string? AccommodationCode, string MealCode,
    bool FlightIncluded, decimal Price, string Currency, decimal? PriceRub,
    Availability Hotel, Availability FlightThere, Availability FlightBack,
    bool InstantConfirm, string? SourceTourUrl);
public enum Availability { Unknown, Available, OnRequest, None }

public sealed record PriceListScope(string DepartureCityCode, string CountryCode, DateOnly DateFrom, DateOnly DateTo);
public sealed record PriceListPage(IReadOnlyList<SourceOffer> Offers, string? NextCursor);
public sealed record HotOfferScope(string DepartureCityCode, string? CountryCode);
public sealed record HotOfferPage(IReadOnlyList<SourceOffer> Offers);

public sealed record SourceOfferRef(string Value);
public sealed record ActualizeResult(ActualizeStatus Status, SourceOffer? Offer,
    IReadOnlyList<FlightSegment> Flights, IReadOnlyList<Surcharge> Surcharges, decimal? TotalPrice, string? Currency);
public enum ActualizeStatus { Confirmed, PriceChanged, NotAvailable, Failed }
public sealed record FlightSegment(string Direction, string Carrier, string FlightNumber,
    string FromAirport, string ToAirport, DateTime DepartsAtLocal, DateTime ArrivesAtLocal);
public sealed record Surcharge(string Name, decimal Amount, string Currency);
public sealed record SourceHealth(bool Ok, string? Message);
