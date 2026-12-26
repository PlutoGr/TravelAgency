using System.Collections.Concurrent;
using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Adapters.DemoAggregator;

/// <summary>
/// Демонстрационный переходник в формате агрегатора: справочники, отели, поиск с опросом,
/// актуализация и горящие. Данные строятся из зерна и даты TimeProvider.
/// </summary>
public sealed class DemoAggregatorAdapter : ISourceAdapter
{
    public const double ActualizeConfirmedShare = 0.70;
    public const double ActualizePriceChangedShare = 0.20;
    public const double ActualizeNotAvailableShare = 0.10;
    public const int SearchPollsToComplete = 4;

    private readonly DemoAggregatorOptions _options;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, SearchSession> _searches = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _searchOrder = new();
    private readonly object _catalogLock = new();
    private DemoAggregatorCatalog? _catalog;
    private int _catalogSeed;

    public DemoAggregatorAdapter(DemoAggregatorOptions options, TimeProvider clock)
    {
        _options = options;
        _clock = clock;
    }

    public string AdapterType => "demo-aggregator";

    public SourceCapabilities Capabilities =>
        SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
        | SourceCapabilities.Actualize | SourceCapabilities.HotOffers;

    public async Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct)
    {
        await BeforeCallAsync("GetDictionary:" + kind + ":" + cursor, ct);
        var items = Catalog().Dictionary(kind);
        return Page(items, cursor, (slice, next) => new DictionaryPage(slice, next));
    }

    public async Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
    {
        await BeforeCallAsync("GetHotels:" + countryCode + ":" + cursor, ct);
        var hotels = Catalog().Hotels;
        if (!string.IsNullOrWhiteSpace(countryCode))
            hotels = hotels.Where(h => h.CountryCode == countryCode).ToList();
        return Page(hotels, cursor, (slice, next) => new HotelPage(slice, next));
    }

    public async Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
    {
        await BeforeCallAsync("StartSearch:" + QueryKey(query), ct);
        var today = Today();
        var offers = BuildSearchOffers(query, today);
        var id = "s-" + StableHash.Of(_options.Seed, QueryKey(query) + ":" + today.DayNumber).ToString("x8")
                 + "-" + Guid.NewGuid().ToString("N")[..8];
        _searches[id] = new SearchSession(offers);
        _searchOrder.Enqueue(id);
        TrimSearches(id);
        return new SearchHandle(id, _clock.GetUtcNow());
    }

    public async Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
    {
        await BeforeCallAsync("PollSearch:" + handle.SourceSearchId, ct);
        if (!_searches.TryGetValue(handle.SourceSearchId, out var session))
            throw new SourceContractException("Сессия поиска не найдена.");

        int poll;
        lock (session.Sync)
        {
            session.Polls++;
            poll = session.Polls;
        }

        var completed = poll >= SearchPollsToComplete;
        var progress = completed ? 100 : Math.Min(99, poll * 100 / SearchPollsToComplete);
        var chunk = Chunk(session.Offers, poll, SearchPollsToComplete);
        return new SearchPoll(progress, completed, chunk, completed ? null : poll.ToString());
    }

    public Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
        => throw new NotSupportedException("Источник demo-aggregator не отдаёт прайс-лист.");

    public async Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
    {
        await BeforeCallAsync("GetHotOffers:" + scope.DepartureCityCode + ":" + scope.CountryCode, ct);
        var today = Today();
        var hotels = Catalog().Hotels.ToDictionary(h => h.Code, StringComparer.Ordinal);
        var offers = new List<SourceOffer>();
        foreach (var hotel in Catalog().Hotels)
        {
            if (scope.CountryCode is not null && hotel.CountryCode != scope.CountryCode)
                continue;
            if (StableHash.Mod(_options.Seed, "hot:" + hotel.Code, 5) != 0)
                continue;

            var operators = Catalog().Operators;
            var op = operators[StableHash.Mod(_options.Seed, "hot-op:" + hotel.Code, operators.Count)];
            var date = today.AddDays(3 + StableHash.Mod(_options.Seed, "hot-day:" + hotel.Code, 8));
            offers.Add(MakeOffer(hotel, op.Code, scope.DepartureCityCode, date, 7, 2, [], "AI", today));
        }

        offers.RemoveAll(o => o.DepartureCityCode != scope.DepartureCityCode
                              || (scope.CountryCode is not null && hotels[o.HotelCode].CountryCode != scope.CountryCode));
        return new HotOfferPage(offers);
    }

    public async Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
    {
        await BeforeCallAsync("Actualize:" + offer.Value, ct);
        if (!TryParseRef(offer.Value, out var parsed))
            return new ActualizeResult(ActualizeStatus.NotAvailable, null, [], [], null, null);

        var today = Today();
        if (parsed.DayNumber != today.DayNumber)
            return new ActualizeResult(ActualizeStatus.NotAvailable, null, [], [], null, null);

        Catalog().HotelsByCode.TryGetValue(parsed.HotelCode, out var hotel);
        if (hotel is null)
            return new ActualizeResult(ActualizeStatus.NotAvailable, null, [], [], null, null);

        var original = MakeOffer(hotel, parsed.OperatorCode, parsed.City, parsed.Departure, parsed.Nights,
            parsed.Adults, parsed.ChildAges, parsed.Meal, today);
        if (!string.Equals(original.SourceOfferRef, offer.Value, StringComparison.Ordinal))
            return new ActualizeResult(ActualizeStatus.NotAvailable, null, [], [], null, null);

        var bucket = StableHash.Mod(_options.Seed, "act:" + today.DayNumber + ":" + offer.Value, 100);
        if (bucket < 70)
        {
            return new ActualizeResult(ActualizeStatus.Confirmed, original, Flights(original), [], original.Price, original.Currency);
        }

        if (bucket < 90)
        {
            var changedPrice = original.Price + 500 + StableHash.Mod(_options.Seed, "dprice:" + offer.Value, 1500);
            var changed = original with { Price = changedPrice, PriceRub = changedPrice };
            return new ActualizeResult(ActualizeStatus.PriceChanged, changed, Flights(changed), [], changedPrice, changed.Currency);
        }

        return new ActualizeResult(ActualizeStatus.NotAvailable, null, [], [], null, null);
    }

    public async Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
    {
        await BeforeCallAsync("CheckHealth", ct);
        return new SourceHealth(true, null);
    }

    private async Task BeforeCallAsync(string callKey, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_options.ResponseLatencyMs > 0)
            await Task.Delay(TimeSpan.FromMilliseconds(_options.ResponseLatencyMs), _clock, ct);

        var share = Math.Clamp(_options.ErrorShare, 0, 1);
        if (share <= 0)
            return;

        var roll = StableHash.Mod(_options.Seed, "err:" + callKey, 10_000) / 10_000.0;
        if (roll >= share)
            return;

        var kind = StableHash.Mod(_options.Seed, "err-kind:" + callKey, 3);
        throw kind switch
        {
            0 => new SourceUnavailableException("Демонстрационный источник временно недоступен."),
            1 => new SourceRateLimitedException("Демонстрационный источник ограничил частоту.") { RetryAfter = TimeSpan.FromSeconds(1) },
            _ => new SourceContractException("Демонстрационный источник вернул ответ не по контракту.")
        };
    }

    private DemoAggregatorCatalog Catalog()
    {
        lock (_catalogLock)
        {
            if (_catalog is null || _catalogSeed != _options.Seed)
            {
                _catalog = DemoAggregatorCatalog.Build(_options.Seed);
                _catalogSeed = _options.Seed;
            }

            return _catalog;
        }
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);

    private void TrimSearches(string keepId)
    {
        while (_searches.Count > 200 && _searchOrder.TryDequeue(out var oldest))
        {
            if (string.Equals(oldest, keepId, StringComparison.Ordinal))
            {
                _searchOrder.Enqueue(oldest);
                break;
            }

            _searches.TryRemove(oldest, out _);
        }
    }

    private List<SourceOffer> BuildSearchOffers(SourceSearchQuery query, DateOnly today)
    {
        var catalog = Catalog();
        if (!catalog.DepartureCities.Any(c => c.Code == query.DepartureCityCode))
            return [];

        var hotels = catalog.Hotels.Where(h => h.CountryCode == query.CountryCode);
        if (query.ResortCodes.Count > 0)
            hotels = hotels.Where(h => query.ResortCodes.Contains(h.ResortCode));
        if (query.HotelCodes.Count > 0)
            hotels = hotels.Where(h => query.HotelCodes.Contains(h.Code));
        if (query.StarsFrom is { } starsFrom)
            hotels = hotels.Where(h => (h.Stars ?? 0) >= starsFrom);

        var meals = query.MealCodes.Count > 0
            ? catalog.Meals.Where(m => query.MealCodes.Contains(m.Code)).Select(m => m.Code).ToArray()
            : catalog.Meals.Select(m => m.Code).ToArray();
        if (meals.Length == 0)
            return [];

        var offers = new List<SourceOffer>();
        foreach (var hotel in hotels)
        {
            var operatorCount = 2 + StableHash.Mod(_options.Seed, "ops:" + hotel.Code, 2);
            for (var i = 0; i < operatorCount; i++)
            {
                var op = catalog.Operators[(StableHash.Mod(_options.Seed, "op:" + hotel.Code, catalog.Operators.Count) + i) % catalog.Operators.Count];
                var span = Math.Max(0, query.DateTo.DayNumber - query.DateFrom.DayNumber);
                var date = query.DateFrom.AddDays(span == 0 ? 0 : StableHash.Mod(_options.Seed, "day:" + hotel.Code + op.Code, span + 1));
                var nightsSpan = Math.Max(0, query.NightsTo - query.NightsFrom);
                var nights = query.NightsFrom + (nightsSpan == 0 ? 0 : StableHash.Mod(_options.Seed, "nights:" + hotel.Code + op.Code, nightsSpan + 1));
                var meal = meals[StableHash.Mod(_options.Seed, "meal:" + hotel.Code + op.Code, meals.Length)];
                offers.Add(MakeOffer(hotel, op.Code, query.DepartureCityCode, date, nights, query.Adults, query.ChildAges, meal, today));
            }
        }

        return offers;
    }

    private SourceOffer MakeOffer(
        SourceHotel hotel,
        string operatorCode,
        string city,
        DateOnly departure,
        int nights,
        int adults,
        IReadOnlyList<int> childAges,
        string meal,
        DateOnly today)
    {
        var price = 40_000 + StableHash.Mod(_options.Seed, "price:" + hotel.Code + operatorCode + meal, 80_000)
                    + adults * 1500 + childAges.Count * 800;
        var childKey = string.Join('-', childAges);
        var refValue = string.Join('|',
            hotel.Code, operatorCode, city, departure.DayNumber, nights, adults, childKey, meal, today.DayNumber);
        return new SourceOffer(
            refValue, operatorCode, hotel.Code, city, departure, nights, adults, childAges.ToArray(),
            "Стандарт", "STD", adults + "ADL", meal, true, price, "RUB", price,
            Availability.Available, Availability.Available, Availability.Available, true, null);
    }

    private static bool TryParseRef(string value, out ParsedRef parsed)
    {
        parsed = default;
        var parts = value.Split('|');
        if (parts.Length != 9)
            return false;
        if (!int.TryParse(parts[3], out var departureDay)
            || !int.TryParse(parts[4], out var nights)
            || !int.TryParse(parts[5], out var adults)
            || !int.TryParse(parts[8], out var dayNumber))
            return false;

        int[] children;
        try
        {
            children = string.IsNullOrEmpty(parts[6])
                ? []
                : parts[6].Split('-').Select(int.Parse).ToArray();
        }
        catch (FormatException)
        {
            return false;
        }

        try
        {
            parsed = new ParsedRef(parts[0], parts[1], parts[2], DateOnly.FromDayNumber(departureDay), nights, adults, children, parts[7], dayNumber);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static IReadOnlyList<FlightSegment> Flights(SourceOffer offer)
    {
        var depart = offer.DepartureDate.ToDateTime(new TimeOnly(8, 0));
        var arrive = depart.AddHours(4);
        var backDepart = offer.DepartureDate.AddDays(offer.Nights).ToDateTime(new TimeOnly(14, 0));
        return
        [
            new FlightSegment("there", "DM", "DM100", offer.DepartureCityCode, "AYT", depart, arrive),
            new FlightSegment("back", "DM", "DM101", "AYT", offer.DepartureCityCode, backDepart, backDepart.AddHours(4))
        ];
    }

    private static TPage Page<TItem, TPage>(
        IReadOnlyList<TItem> items,
        string? cursor,
        Func<IReadOnlyList<TItem>, string?, TPage> factory)
    {
        var offset = 0;
        if (!string.IsNullOrEmpty(cursor) && (!int.TryParse(cursor, out offset) || offset < 0 || offset > items.Count))
            throw new SourceContractException("Курсор страницы задан неверно.");

        var slice = items.Skip(offset).Take(DemoAggregatorCatalog.PageSize).ToList();
        var nextOffset = offset + slice.Count;
        var next = nextOffset < items.Count ? nextOffset.ToString() : null;
        return factory(slice, next);
    }

    private static IReadOnlyList<SourceOffer> Chunk(IReadOnlyList<SourceOffer> offers, int poll, int polls)
    {
        if (offers.Count == 0)
            return [];
        var size = (int)Math.Ceiling(offers.Count / (double)polls);
        var start = Math.Min(offers.Count, (poll - 1) * size);
        var end = poll >= polls ? offers.Count : Math.Min(offers.Count, poll * size);
        return offers.Skip(start).Take(Math.Max(0, end - start)).ToList();
    }

    private static string QueryKey(SourceSearchQuery query)
        => string.Join(':',
            query.DepartureCityCode, query.CountryCode,
            string.Join(',', query.ResortCodes), string.Join(',', query.HotelCodes),
            query.DateFrom.DayNumber, query.DateTo.DayNumber,
            query.NightsFrom, query.NightsTo, query.Adults,
            string.Join(',', query.ChildAges), string.Join(',', query.MealCodes),
            query.StarsFrom);

    private sealed class SearchSession(IReadOnlyList<SourceOffer> offers)
    {
        public IReadOnlyList<SourceOffer> Offers { get; } = offers;
        public int Polls { get; set; }
        public object Sync { get; } = new();
    }

    private readonly record struct ParsedRef(
        string HotelCode, string OperatorCode, string City, DateOnly Departure,
        int Nights, int Adults, int[] ChildAges, string Meal, int DayNumber);
}
