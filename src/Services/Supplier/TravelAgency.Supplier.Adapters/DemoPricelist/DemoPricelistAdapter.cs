using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Adapters.DemoPricelist;

/// <summary>
/// Демонстрационный переходник в формате выгрузки оператора: справочники, отели,
/// прайс-лист и актуализация. Данные строятся из зерна и даты TimeProvider.
/// </summary>
public sealed class DemoPricelistAdapter : ISourceAdapter
{
    private readonly DemoPricelistOptions _options;
    private readonly TimeProvider _clock;
    private readonly object _catalogLock = new();
    private DemoPricelistCatalog? _catalog;
    private int _catalogSeed;

    public DemoPricelistAdapter(DemoPricelistOptions options, TimeProvider clock)
    {
        _options = options;
        _clock = clock;
    }

    public string AdapterType => "demo-pricelist";

    public SourceCapabilities Capabilities =>
        SourceCapabilities.Dictionaries | SourceCapabilities.Hotels
        | SourceCapabilities.PriceList | SourceCapabilities.Actualize;

    public async Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct)
    {
        await BeforeCallAsync("GetDictionary:" + kind + ":" + cursor, ct);
        return Page(Catalog().Dictionary(kind), cursor, (slice, next) => new DictionaryPage(slice, next));
    }

    public async Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
    {
        await BeforeCallAsync("GetHotels:" + countryCode + ":" + cursor, ct);
        return Page(Catalog().Hotels(countryCode), cursor, (slice, next) => new HotelPage(slice, next));
    }

    public Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
        => throw new NotSupportedException("Источник demo-pricelist не выполняет онлайн-поиск.");

    public Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
        => throw new NotSupportedException("Источник demo-pricelist не выполняет онлайн-поиск.");

    public async Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
    {
        await BeforeCallAsync("GetPriceList:" + scope.DepartureCityCode + ":" + scope.CountryCode + ":" + cursor, ct);
        var today = Today();
        var offers = Catalog().PriceRows(_options.Seed, scope, today)
            .Select(row => Catalog().ToOffer(row, today))
            .ToList();
        return Page(offers, cursor, (slice, next) => new PriceListPage(slice, next));
    }

    public Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
        => throw new NotSupportedException("Источник demo-pricelist не отдаёт горящие предложения.");

    public async Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
    {
        await BeforeCallAsync("Actualize:" + offer.Value, ct);
        if (!TryParseRef(offer.Value, out var parsed))
            return new ActualizeResult(ActualizeStatus.NotAvailable, null, [], [], null, null);

        var today = Today();
        if (parsed.DayNumber != today.DayNumber)
            return new ActualizeResult(ActualizeStatus.NotAvailable, null, [], [], null, null);

        if (!Catalog().HotelsById.ContainsKey(parsed.HotelCode))
            return new ActualizeResult(ActualizeStatus.NotAvailable, null, [], [], null, null);

        var row = new BgPriceRow(
            parsed.HotelCode, parsed.OperatorCode, parsed.City, parsed.Departure, parsed.Nights,
            parsed.Adults, parsed.ChildAges, "STD", "STD", parsed.Meal, 0, false, false, true, true);
        var rebuilt = Catalog().PriceRows(_options.Seed, new PriceListScope(parsed.City, Catalog().HotelsById[parsed.HotelCode].CountryId, parsed.Departure, parsed.Departure), today)
            .Select(r => Catalog().ToOffer(r, today))
            .FirstOrDefault(o => o.SourceOfferRef == offer.Value);
        if (rebuilt is null)
        {
            var fallback = Catalog().ToOffer(row with { Price = 40_000 }, today);
            if (!string.Equals(fallback.SourceOfferRef, offer.Value, StringComparison.Ordinal)
                && Catalog().ToOffer(row with { Room = "FAM", RoomCode = "FAM", Price = 40_000 }, today).SourceOfferRef != offer.Value)
                return new ActualizeResult(ActualizeStatus.NotAvailable, null, [], [], null, null);
            rebuilt = string.Equals(fallback.SourceOfferRef, offer.Value, StringComparison.Ordinal)
                ? fallback
                : Catalog().ToOffer(row with { Room = "FAM", RoomCode = "FAM", Price = 40_000 }, today);
        }

        var bucket = StableHash.Mod(_options.Seed, "act:" + today.DayNumber + ":" + offer.Value, 100);
        if (bucket < 70)
            return new ActualizeResult(ActualizeStatus.Confirmed, rebuilt, Flights(rebuilt), [], rebuilt.Price, rebuilt.Currency);
        if (bucket < 90)
        {
            var changedPrice = rebuilt.Price + 500 + StableHash.Mod(_options.Seed, "dprice:" + offer.Value, 1500);
            var changed = rebuilt with { Price = changedPrice, PriceRub = changedPrice };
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

    private DemoPricelistCatalog Catalog()
    {
        lock (_catalogLock)
        {
            if (_catalog is null || _catalogSeed != _options.Seed)
            {
                _catalog = DemoPricelistCatalog.Build(_options.Seed);
                _catalogSeed = _options.Seed;
            }

            return _catalog;
        }
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);

    private static TPage Page<TItem, TPage>(
        IReadOnlyList<TItem> items,
        string? cursor,
        Func<IReadOnlyList<TItem>, string?, TPage> factory)
    {
        var offset = 0;
        if (!string.IsNullOrEmpty(cursor) && (!int.TryParse(cursor, out offset) || offset < 0 || offset > items.Count))
            throw new SourceContractException("Курсор страницы задан неверно.");

        var slice = items.Skip(offset).Take(DemoPricelistCatalog.PageSize).ToList();
        var nextOffset = offset + slice.Count;
        var next = nextOffset < items.Count ? nextOffset.ToString() : null;
        return factory(slice, next);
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
            children = string.IsNullOrEmpty(parts[6]) ? [] : parts[6].Split('-').Select(int.Parse).ToArray();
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
            new FlightSegment("there", "BG", "BG100", offer.DepartureCityCode, "AYT", depart, arrive),
            new FlightSegment("back", "BG", "BG101", "AYT", offer.DepartureCityCode, backDepart, backDepart.AddHours(4))
        ];
    }

    private readonly record struct ParsedRef(
        string HotelCode, string OperatorCode, string City, DateOnly Departure,
        int Nights, int Adults, int[] ChildAges, string Meal, int DayNumber);
}
