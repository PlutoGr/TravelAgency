using TravelAgency.Supplier.Adapters.DemoAggregator;
using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Adapters.DemoPricelist;

/// <summary>Строит локальную JSON-подобную выгрузку и переводит её в контракт переходника.</summary>
internal sealed class DemoPricelistCatalog
{
    public const int PageSize = 25;
    public const int AggregatorSeed = DemoAggregatorOptions.DefaultSeed;
    public const string UnknownMealId = "SPEC";

    public required DemoPricelistExport Export { get; init; }
    public required DemoAggregatorCatalog Aggregator { get; init; }
    public required IReadOnlyDictionary<string, BgHotel> HotelsById { get; init; }
    public required IReadOnlyDictionary<string, string> CountryNames { get; init; }
    public required IReadOnlyDictionary<string, string> CityCountry { get; init; }

    public static DemoPricelistCatalog Build(int seed)
    {
        var aggregator = DemoAggregatorCatalog.Build(AggregatorSeed);
        var countries = aggregator.Countries
            .Select((c, i) => new BgCountry((100 + i).ToString(), c.Name))
            .ToArray();
        var countryByName = countries.ToDictionary(c => c.Name, c => c.Id, StringComparer.Ordinal);
        var aggregatorCountryName = aggregator.Countries.ToDictionary(c => c.Code, c => c.Name, StringComparer.Ordinal);

        var cities = aggregator.Resorts
            .Select((r, i) => new BgCity(
                (200 + i).ToString(),
                r.Name,
                countryByName[aggregatorCountryName[r.ParentCode!]]))
            .ToArray();
        var cityByResortName = cities.ToDictionary(c => c.Name, c => c, StringComparer.Ordinal);
        var aggregatorResortName = aggregator.Resorts.ToDictionary(r => r.Code, r => r.Name, StringComparer.Ordinal);

        var departure = aggregator.DepartureCities
            .Select((c, i) => new BgDepartureCity((10 + i).ToString(), c.Name))
            .ToArray();

        var meals = new[]
        {
            new BgMeal("RO", "Без питания"),
            new BgMeal("BB", "Завтрак"),
            new BgMeal("HB", "Полупансион"),
            new BgMeal("FB", "Полный пансион"),
            new BgMeal("AI", "Все включено"),
            new BgMeal("UAI", "Ультра все включено"),
            new BgMeal(UnknownMealId, "Фирменное питание")
        };

        var operators = aggregator.Operators
            .Select((o, i) => new BgOperator((300 + i).ToString(), o.Name))
            .ToArray();

        var hotels = new List<BgHotel>();
        var shared = aggregator.Hotels.Take(18).ToArray();
        for (var i = 0; i < shared.Length; i++)
        {
            var hotel = shared[i];
            hotels.Add(new BgHotel(
                "BG" + (1000 + i),
                hotel.Name + " BG",
                countryByName[aggregatorCountryName[hotel.CountryCode]],
                cityByResortName[aggregatorResortName[hotel.ResortCode]].Id,
                hotel.Stars ?? 4,
                hotel.Latitude,
                hotel.Longitude,
                hotel.Code));
        }

        var disputedSource = aggregator.Hotels[0];
        hotels.Add(new BgHotel(
            "BG1099",
            disputedSource.Name + " плюс",
            countryByName[aggregatorCountryName[disputedSource.CountryCode]],
            cityByResortName[aggregatorResortName[disputedSource.ResortCode]].Id,
            disputedSource.Stars ?? 4,
            null,
            null,
            null));

        for (var i = 0; i < 8; i++)
        {
            var resort = cities[i % cities.Length];
            hotels.Add(new BgHotel(
                "BG" + (2000 + i),
                "Прайс отель " + (i + 1) + " s" + seed,
                resort.CountryId,
                resort.Id,
                3 + (i % 3),
                21 + i * 0.2,
                31 + i * 0.2,
                null));
        }

        var export = new DemoPricelistExport
        {
            Countries = countries,
            Cities = cities,
            DepartureCities = departure,
            Meals = meals,
            Operators = operators,
            Hotels = hotels
        };

        return new DemoPricelistCatalog
        {
            Export = export,
            Aggregator = aggregator,
            HotelsById = hotels.ToDictionary(h => h.Id, StringComparer.Ordinal),
            CountryNames = countries.ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal),
            CityCountry = cities.ToDictionary(c => c.Id, c => c.CountryId, StringComparer.Ordinal)
        };
    }

    public IReadOnlyList<DictionaryItem> Dictionary(DictionaryKind kind) => kind switch
    {
        DictionaryKind.Countries => Export.Countries.Select(c => Item(c.Id, c.Name)).ToList(),
        DictionaryKind.Resorts => Export.Cities.Select(c => new DictionaryItem(c.Id, c.Name, c.CountryId, Empty())).ToList(),
        DictionaryKind.DepartureCities => Export.DepartureCities.Select(c => Item(c.Id, c.Name)).ToList(),
        DictionaryKind.Meals => Export.Meals.Select(m => Item(m.Id, m.Name)).ToList(),
        DictionaryKind.Operators => Export.Operators.Select(o => Item(o.Id, o.Name)).ToList(),
        DictionaryKind.HotelCategories => [Item("3", "Три звезды"), Item("4", "Четыре звезды"), Item("5", "Пять звезд")],
        DictionaryKind.Currencies => [Item("RUB", "Рубль")],
        _ => throw new SourceContractException("Неизвестный вид справочника.")
    };

    public IReadOnlyList<SourceHotel> Hotels(string? countryCode)
    {
        var hotels = Export.Hotels.Select(ToSourceHotel);
        if (!string.IsNullOrWhiteSpace(countryCode))
            hotels = hotels.Where(h => h.CountryCode == countryCode);
        return hotels.ToList();
    }

    public IReadOnlyList<BgPriceRow> PriceRows(int seed, PriceListScope scope, DateOnly today)
    {
        if (!Export.DepartureCities.Any(c => c.Id == scope.DepartureCityCode))
            return [];

        var hotels = Export.Hotels.Where(h => h.CountryId == scope.CountryCode).ToList();
        var from = scope.DateFrom < today ? today : scope.DateFrom;
        var to = scope.DateTo;
        if (from > to)
            return [];
        if (to.DayNumber - from.DayNumber > 21)
            to = from.AddDays(21);

        var rows = new List<BgPriceRow>();
        foreach (var hotel in hotels)
        {
            if (hotel.SharedAggregatorCode is { } sharedCode)
                rows.AddRange(SharedOffers(seed, hotel, sharedCode, scope.DepartureCityCode, from, to, today));
            else
                rows.AddRange(UniqueOffers(seed, hotel, scope.DepartureCityCode, from, to, today));
        }

        return rows
            .OrderBy(r => r.DateBeg)
            .ThenBy(r => r.HotelId, StringComparer.Ordinal)
            .ThenBy(r => r.OperatorId, StringComparer.Ordinal)
            .ThenBy(r => r.Nights)
            .ToList();
    }

    public SourceOffer ToOffer(BgPriceRow row, DateOnly today)
    {
        var meal = TranslateMeal(row.MealId);
        var hotelAvailability = row.HotelStop ? Availability.None : Availability.Available;
        var flightAvailability = row.FlightStop ? Availability.None : Availability.Available;
        var childKey = string.Join('-', row.ChildAges);
        var refValue = string.Join('|',
            row.HotelId, row.OperatorId, row.DepartureCityId, row.DateBeg.DayNumber, row.Nights,
            row.Adults, childKey, row.MealId, today.DayNumber);
        return new SourceOffer(
            refValue, row.OperatorId, row.HotelId, row.DepartureCityId, row.DateBeg, row.Nights,
            row.Adults, row.ChildAges.ToArray(), RoomName(row.RoomCode), row.RoomCode, row.Adults + "ADL",
            meal, row.FlightIncluded, row.Price, "RUB", row.Price,
            hotelAvailability, flightAvailability, flightAvailability, row.InstantConfirm, null);
    }

    public static string TranslateMeal(string mealId) => mealId.ToUpperInvariant() switch
    {
        "RO" or "BB" or "HB" or "FB" or "AI" or "UAI" => mealId.ToUpperInvariant(),
        _ => mealId
    };

    private IEnumerable<BgPriceRow> SharedOffers(
        int seed, BgHotel hotel, string aggregatorCode, string city, DateOnly from, DateOnly to, DateOnly today)
    {
        var aggregator = Aggregator;
        var sourceHotel = aggregator.HotelsByCode[aggregatorCode];
        var operatorCount = 2 + DemoAggregatorHash.Mod(AggregatorSeed, "ops:" + sourceHotel.Code, 2);
        var queryFrom = today.AddDays(14);
        var queryTo = today.AddDays(21);
        for (var i = 0; i < operatorCount; i++)
        {
            var aggOp = aggregator.Operators[
                (DemoAggregatorHash.Mod(AggregatorSeed, "op:" + sourceHotel.Code, aggregator.Operators.Count) + i)
                % aggregator.Operators.Count];
            var opIndex = aggregator.Operators.ToList().FindIndex(o => o.Code == aggOp.Code);
            var bgOp = Export.Operators[opIndex];
            var span = Math.Max(0, queryTo.DayNumber - queryFrom.DayNumber);
            var date = queryFrom.AddDays(span == 0 ? 0 : DemoAggregatorHash.Mod(AggregatorSeed, "day:" + sourceHotel.Code + aggOp.Code, span + 1));
            var nightsSpan = 3;
            var nights = 7 + DemoAggregatorHash.Mod(AggregatorSeed, "nights:" + sourceHotel.Code + aggOp.Code, nightsSpan + 1);
            var meals = aggregator.Meals.Select(m => m.Code).ToArray();
            var meal = meals[DemoAggregatorHash.Mod(AggregatorSeed, "meal:" + sourceHotel.Code + aggOp.Code, meals.Length)];
            if (date >= from && date <= to)
                yield return Row(seed, hotel, bgOp.Id, city, date, nights, 2, [], meal, today, cheaper: true);

            var snapshotDay = from > today.AddDays(14) ? from : today.AddDays(14);
            if (snapshotDay >= from && snapshotDay <= to)
                yield return Row(seed, hotel, bgOp.Id, city, snapshotDay, 7, 2, [], "AI", today, cheaper: false);
        }
    }

    private IEnumerable<BgPriceRow> UniqueOffers(int seed, BgHotel hotel, string city, DateOnly from, DateOnly to, DateOnly today)
    {
        var op = Export.Operators[StableHash.Mod(seed, "uop:" + hotel.Id, Export.Operators.Count)];
        var meal = hotel.Id == "BG2000" ? UnknownMealId : "HB";
        yield return Row(seed, hotel, op.Id, city, from, 7, 2, [], meal, today, cheaper: false, room: "FAM");
    }

    private BgPriceRow Row(
        int seed,
        BgHotel hotel,
        string operatorId,
        string city,
        DateOnly date,
        int nights,
        int adults,
        IReadOnlyList<int> children,
        string meal,
        DateOnly today,
        bool cheaper,
        string room = "STD")
    {
        var price = 35_000 + StableHash.Mod(seed, "price:" + hotel.Id + operatorId + meal + date.DayNumber + nights, 70_000)
                    + adults * 1200;
        if (cheaper)
            price += 2500;
        var hotelStop = StableHash.Mod(seed, "hstop:" + hotel.Id + date.DayNumber, 40) == 0;
        var flightStop = StableHash.Mod(seed, "fstop:" + hotel.Id + date.DayNumber, 50) == 0;
        var instant = StableHash.Mod(seed, "inst:" + hotel.Id, 7) != 0;
        return new BgPriceRow(
            hotel.Id, operatorId, city, date, nights, adults, children, room, room, meal, price,
            hotelStop, flightStop, instant, true);
    }

    private SourceHotel ToSourceHotel(BgHotel hotel)
        => new(hotel.Id, hotel.Name, hotel.CountryId, hotel.CityId, hotel.Stars, hotel.Latitude, hotel.Longitude);

    private static IEnumerable<DateOnly> Days(DateOnly from, DateOnly to)
    {
        for (var day = from; day <= to; day = day.AddDays(1))
            yield return day;
    }

    private static string RoomName(string code) => code == "FAM" ? "Семейный" : "Стандарт";

    private static DictionaryItem Item(string code, string name) => new(code, name, null, Empty());

    private static IReadOnlyDictionary<string, string> Empty() => new Dictionary<string, string>();
}

/// <summary>Тот же хеш, что у demo-aggregator, чтобы совпали дата, ночи, питание и оператор.</summary>
internal static class DemoAggregatorHash
{
    public static int Mod(int seed, string text, int modulo)
        => TravelAgency.Supplier.Adapters.DemoAggregator.StableHash.Mod(seed, text, modulo);
}
