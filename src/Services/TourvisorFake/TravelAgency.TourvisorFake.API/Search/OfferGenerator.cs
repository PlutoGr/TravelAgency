using TravelAgency.TourvisorFake.API.Catalog;

namespace TravelAgency.TourvisorFake.API.Search;

internal sealed class OfferGenerator(CatalogSnapshot catalog, TourIdMap tourIds)
{
    public IReadOnlyList<IGrouping<int, GeneratedTour>> Generate(SearchQuery query, DateOnly today)
    {
        var hotels = catalog.Hotels
            .Where(h => h.CountryId == query.CountryId)
            .Where(h => query.HotelIds is null || query.HotelIds.Contains(h.Id))
            .Where(h => query.RegionIds is null || query.RegionIds.Contains(h.RegionId))
            .Where(h => query.HotelTypes is null || query.HotelTypes.Contains(h.Type))
            .Where(h => query.HotelCategory is null || h.Category >= query.HotelCategory)
            .Where(h => MatchesRating(h.Rating, query.HotelRating))
            .OrderBy(h => h.Id)
            .ToArray();

        var operators = catalog.Operators
            .Where(o => query.OperatorIds is null || query.OperatorIds.Contains(o.Id))
            .OrderBy(o => o.Id)
            .ToArray();

        if (hotels.Length == 0 || operators.Length == 0)
            return [];

        if (query.NightsFrom > query.NightsTo)
            return [];

        var dateFrom = query.DateFrom < today ? today : query.DateFrom;
        if (dateFrom > query.DateTo)
            return [];

        var mealMin = query.Meal ?? 1;
        var meals = catalog.Meals.Where(m => m.Id >= mealMin).ToArray();
        if (meals.Length == 0)
            return [];

        var tours = new List<GeneratedTour>();
        if (catalog.Reduced)
            FillReduced(tours, query, hotels, operators, meals, dateFrom);
        else
            FillFull(tours, query, hotels, operators, meals, dateFrom);

        tours = tours
            .GroupBy(t => t.Key.TourId)
            .Select(g => g.First())
            .ToList();

        var filtered = tours
            .Where(t => query.PriceFrom is null || t.Key.Price >= query.PriceFrom)
            .Where(t => query.PriceTo is null || t.Key.Price <= query.PriceTo)
            .ToArray();

        foreach (var tour in filtered)
            tourIds.Remember(tour.Key);

        return filtered
            .GroupBy(t => t.Key.HotelId)
            .OrderBy(g => g.Key)
            .ToArray();
    }

    public GeneratedTour? FindTour(int tourId)
    {
        if (!tourIds.TryGet(tourId, out var key) || key is null)
            return null;
        if (!catalog.HotelsById.TryGetValue(key.HotelId, out var hotel))
            return null;
        var room = hotel.RoomTypes[Math.Clamp(key.RoomIndex, 0, hotel.RoomTypes.Count - 1)];
        return new GeneratedTour { Key = key, RoomType = room };
    }

    private void FillReduced(
        List<GeneratedTour> tours,
        SearchQuery query,
        HotelRecord[] hotels,
        OperatorItem[] operators,
        MealItem[] meals,
        DateOnly dateFrom)
    {
        // Широкий поиск уменьшенного профиля: 20-40 туров, все пять видов питания.
        var target = 20 + StableHash.Mod(catalog.Seed, "reduced-count:" + query.CountryId, 21);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var i = 0;
        while (tours.Count < target && i < target * 20)
        {
            var hotel = hotels[i % hotels.Length];
            var op = operators[(i / hotels.Length) % operators.Length];
            var meal = meals[i % meals.Length];
            var tour = CreateTour(query, hotel, op, meal, dateFrom, i);
            var key = $"{tour.Key.HotelId}|{tour.Key.OperatorId}|{tour.Key.MealId}|{tour.Key.Date:yyyyMMdd}|{tour.Key.Nights}|{tour.Key.IsCharter}";
            if (seen.Add(key))
                tours.Add(tour);
            i++;
        }
    }

    private void FillFull(
        List<GeneratedTour> tours,
        SearchQuery query,
        HotelRecord[] hotels,
        OperatorItem[] operators,
        MealItem[] meals,
        DateOnly dateFrom)
    {
        var broad = query.HotelIds is null
            && query.RegionIds is null
            && query.OperatorIds is null
            && query.Meal is null
            && query.HotelCategory is null
            && query.PriceFrom is null
            && query.PriceTo is null
            && query.HotelTypes is null;

        var selectedOperators = broad
            ? operators.Take(10).ToArray()
            : operators;

        foreach (var op in selectedOperators)
        {
            var perOperator = broad
                ? 100 + StableHash.Mod(catalog.Seed, $"full:{query.DepartureId}:{query.CountryId}:{op.Id}", 301)
                : Math.Min(40, 8 + hotels.Length);
            var seen = new HashSet<int>();
            var i = 0;
            while (seen.Count < perOperator && i < perOperator * 8)
            {
                var hotel = hotels[i % hotels.Length];
                var meal = meals[i % meals.Length];
                var tour = CreateTour(query, hotel, op, meal, dateFrom, i + op.Id * 17);
                if (seen.Add(tour.Key.TourId))
                    tours.Add(tour);
                i++;
            }
        }
    }

    private GeneratedTour CreateTour(
        SearchQuery query,
        HotelRecord hotel,
        OperatorItem op,
        MealItem meal,
        DateOnly dateFrom,
        int salt)
    {
        var dateSpan = query.DateTo.DayNumber - dateFrom.DayNumber + 1;
        var date = dateFrom.AddDays(salt % Math.Max(1, dateSpan));
        var nightSpan = query.NightsTo - query.NightsFrom + 1;
        var nights = query.NightsFrom + salt % Math.Max(1, nightSpan);
        var isCharter = query.OnlyCharter || salt % 5 == 0;
        var roomIndex = salt % hotel.RoomTypes.Count;
        var price = 40000
            + hotel.Category * 7000
            + meal.Id * 2500
            + query.Adults * 8000
            + query.ChildAges.Count * 4000
            + nights * 1500
            + op.Id * 30
            + hotel.Id % 500;
        var provisional = new TourKey
        {
            TourId = 0,
            HotelId = hotel.Id,
            OperatorId = op.Id,
            DepartureId = query.DepartureId,
            Date = date,
            Nights = nights,
            MealId = meal.Id,
            RoomIndex = roomIndex,
            Adults = query.Adults,
            Childs = query.ChildAges.Count,
            Price = price,
            Currency = query.Currency,
            IsCharter = isCharter
        };
        var id = tourIds.Allocate(provisional);
        var key = new TourKey
        {
            TourId = id,
            HotelId = provisional.HotelId,
            OperatorId = provisional.OperatorId,
            DepartureId = provisional.DepartureId,
            Date = provisional.Date,
            Nights = provisional.Nights,
            MealId = provisional.MealId,
            RoomIndex = provisional.RoomIndex,
            Adults = provisional.Adults,
            Childs = provisional.Childs,
            Price = provisional.Price,
            Currency = provisional.Currency,
            IsCharter = provisional.IsCharter
        };
        return new GeneratedTour { Key = key, RoomType = hotel.RoomTypes[roomIndex] };
    }

    private static bool MatchesRating(double rating, int? hotelRating) => hotelRating switch
    {
        null or 0 => true,
        2 => rating >= 3.0,
        3 => rating >= 3.5,
        4 => rating >= 4.0,
        5 => rating >= 4.5,
        _ => true
    };
}

internal sealed class TourIdMap(TimeProvider clock, Microsoft.Extensions.Options.IOptions<Options.TourvisorFakeOptions> options)
{
    private readonly object _gate = new();
    private readonly Dictionary<int, TourKey> _byId = [];
    private readonly Dictionary<string, int> _byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<int, DateTimeOffset> _touched = [];

    public int Count
    {
        get { lock (_gate) return _byId.Count; }
    }

    public int Allocate(TourKey key)
    {
        var canonical = Canonical(key);
        lock (_gate)
        {
            PruneUnlocked();
            if (_byKey.TryGetValue(canonical, out var existing))
            {
                _touched[existing] = clock.GetUtcNow();
                return existing;
            }

            var id = (int)(StableHash.Of(596, canonical) & 0x7FFFFFFF);
            if (id == 0)
                id = 1;
            while (_byId.TryGetValue(id, out var other) && Canonical(other) != canonical)
            {
                id++;
                if (id <= 0 || id == int.MaxValue)
                    id = 1;
            }

            var stored = new TourKey
            {
                TourId = id,
                HotelId = key.HotelId,
                OperatorId = key.OperatorId,
                DepartureId = key.DepartureId,
                Date = key.Date,
                Nights = key.Nights,
                MealId = key.MealId,
                RoomIndex = key.RoomIndex,
                Adults = key.Adults,
                Childs = key.Childs,
                Price = key.Price,
                Currency = key.Currency,
                IsCharter = key.IsCharter
            };
            _byId[id] = stored;
            _byKey[canonical] = id;
            _touched[id] = clock.GetUtcNow();
            return id;
        }
    }

    public void Remember(TourKey key) => Allocate(key);

    public bool TryGet(int tourId, out TourKey? key)
    {
        lock (_gate)
        {
            PruneUnlocked();
            if (_byId.TryGetValue(tourId, out var found))
            {
                key = found;
                return true;
            }
        }

        key = null;
        return false;
    }

    private static string Canonical(TourKey key) =>
        $"{key.HotelId}|{key.OperatorId}|{key.DepartureId}|{key.Date:yyyyMMdd}|{key.Nights}|{key.MealId}|{key.RoomIndex}|{key.Adults}|{key.Childs}|{key.Currency}|{key.IsCharter}";

    private void PruneUnlocked()
    {
        var ttl = TimeSpan.FromMinutes(options.Value.SearchTtlMinutes);
        var now = clock.GetUtcNow();
        var expired = _touched.Where(pair => now - pair.Value >= ttl).Select(pair => pair.Key).ToArray();
        foreach (var id in expired)
        {
            if (_byId.Remove(id, out var stored))
                _byKey.Remove(Canonical(stored));
            _touched.Remove(id);
        }
    }
}
