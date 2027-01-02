using TravelAgency.TourvisorFake.API.Options;

namespace TravelAgency.TourvisorFake.API.Catalog;

internal static class CatalogBuilder
{
    private static readonly string[] RoomPool =
    [
        "Стандарт", "Улучшенный", "Семейный", "Люкс", "Студия", "Апартаменты"
    ];

    private static readonly string[] HotelAdjectives =
    [
        "Тихий", "Светлый", "Южный", "Горный", "Прибрежный", "Садовый", "Тёплый", "Ясный", "Морской", "Лесной"
    ];

    private static readonly string[] HotelNouns =
    [
        "берег", "дом", "двор", "сад", "причал", "склон", "парк", "утес", "залив", "квартал"
    ];

    private static readonly string[] OperatorRoots =
    [
        "Север", "Лазурь", "Горизонт", "Меридиан", "Парус", "Кедр", "Астра", "Вектор", "Орион", "Лира",
        "Бриз", "Маяк", "Радуга", "Сокол", "Берёза", "Волна", "Искра", "Гранит", "Лотос", "Янтарь"
    ];

    public static CatalogSnapshot Build(TourvisorFakeOptions options, PhotoIndex photos)
    {
        var reduced = options.IsReduced;
        var seed = options.Seed;

        var countries = SelectCountries(reduced);
        var countryIds = countries.Select(c => c.Id).ToHashSet();
        var regions = SelectRegions(reduced, countryIds);
        var departures = SelectDepartures(reduced);
        var operators = BuildOperators(reduced ? 10 : 100, seed);
        var meals = BuildMeals();
        var hotels = BuildHotels(reduced, seed, countries, regions, photos);
        var arrivals = regions
            .GroupBy(r => r.CountryId)
            .Select((g, i) => new ArrivalItem(i + 1, g.Key, g.First().Name, "A" + (i + 1).ToString("000")))
            .ToArray();
        var subregions = regions
            .Select((r, i) => new SubRegionItem(i + 1, r.Id, r.Name + " центр"))
            .ToArray();

        return new CatalogSnapshot
        {
            Departures = departures,
            Countries = countries,
            Regions = regions,
            Operators = operators,
            Meals = meals,
            Arrivals = arrivals,
            SubRegions = subregions,
            Currencies = [new("RUB", "Российский рубль"), new("USD", "Доллар США"), new("EUR", "Евро"), new("CU", "Условная единица")],
            HotelTypes =
            [
                new(1, "Пляжный отель"),
                new(2, "Горнолыжный отель"),
                new(3, "Городской отель"),
                new(4, "Природный отель"),
                new(5, "Санаторий")
            ],
            Hotels = hotels,
            HotelsById = hotels.ToDictionary(h => h.Id),
            CountriesById = countries.ToDictionary(c => c.Id),
            RegionsById = regions.ToDictionary(r => r.Id),
            DeparturesById = departures.ToDictionary(d => d.Id),
            OperatorsById = operators.ToDictionary(o => o.Id),
            MealsById = meals.ToDictionary(m => m.Id),
            Photos = photos,
            Reduced = reduced,
            Seed = seed
        };
    }

    public static string BuildDescription(CatalogSnapshot catalog, HotelRecord hotel)
    {
        var country = catalog.CountriesById[hotel.CountryId].Name;
        var region = catalog.RegionsById[hotel.RegionId].Name;
        var kind = hotel.HolidayType;
        var parts = new List<string>
        {
            $"{hotel.Name} расположен в местности {region}, страна {country}.",
            $"Это {kind} направление: рядом есть прогулочные маршруты, места отдыха и спокойные улицы.",
            "Номера рассчитаны на пары и семьи, есть базовые удобства и место для багажа.",
            "Завтрак и другие варианты питания зависят от выбранного тарифа тура.",
            "Дорога от аэропорта занимает разумное время, трансфер можно согласовать заранее.",
            "На территории поддерживается порядок, вечером тихо, днём доступны прогулки.",
            "Описание составлено для каталога и не копирует тексты сторонних площадок."
        };

        var text = string.Join(" ", parts);
        var extra = 0;
        while (text.Length < 500)
        {
            extra++;
            text += $" Гостям доступны дополнительные сведения о размещении, пункт {extra}.";
        }

        if (text.Length > 1500)
            text = text[..1500];
        return text;
    }

    private static IReadOnlyList<CountryItem> SelectCountries(bool reduced)
    {
        if (!reduced)
            return Geography.Countries.Select(c => new CountryItem(c.Id, c.Name, c.PhotoRegion)).ToArray();

        string[] names = ["Турция", "Египет", "Австрия", "Норвегия", "Чехия"];
        return names.Select(n =>
        {
            var c = Geography.Countries.Single(x => x.Name == n);
            return new CountryItem(c.Id, c.Name, c.PhotoRegion);
        }).ToArray();
    }

    private static IReadOnlyList<RegionItem> SelectRegions(bool reduced, HashSet<int> countryIds)
    {
        var all = Geography.Resorts
            .Where(r => countryIds.Contains(r.CountryId))
            .Select(r => new RegionItem(r.Id, r.CountryId, r.Name, r.Latitude, r.Longitude))
            .ToArray();
        if (!reduced)
            return all;

        return all
            .GroupBy(r => r.CountryId)
            .SelectMany(g => g.Take(2))
            .ToArray();
    }

    private static IReadOnlyList<DepartureItem> SelectDepartures(bool reduced)
    {
        var all = Geography.Departures
            .Select(d => new DepartureItem(d.Id, d.Name, d.NameGenitive, d.CountryId))
            .ToArray();
        if (!reduced)
            return all;
        return all.Take(4).ToArray();
    }

    private static IReadOnlyList<OperatorItem> BuildOperators(int count, int seed)
    {
        var list = new List<OperatorItem>(count);
        for (var i = 1; i <= count; i++)
        {
            var root = OperatorRoots[(i - 1) % OperatorRoots.Length];
            var name = i <= OperatorRoots.Length ? root + " Тур" : root + " Тур " + i;
            list.Add(new OperatorItem(i, name, name + " компания", name));
        }

        return list;
    }

    private static IReadOnlyList<MealItem> BuildMeals() =>
    [
        new(1, "RO", "Room Only", "Без питания", "Без питания"),
        new(2, "BB", "Bed and Breakfast", "Завтрак", "Только завтрак"),
        new(3, "HB", "Half Board", "Полупансион", "Завтрак и ужин"),
        new(4, "FB", "Full Board", "Полный пансион", "Завтрак, обед и ужин"),
        new(5, "AI", "All Inclusive", "Всё включено", "Всё включено")
    ];

    private static IReadOnlyList<HotelRecord> BuildHotels(
        bool reduced,
        int seed,
        IReadOnlyList<CountryItem> countries,
        IReadOnlyList<RegionItem> regions,
        PhotoIndex photos)
    {
        var hotels = new List<HotelRecord>();
        if (reduced)
        {
            // 12 отелей каждого из пяти типов, 60 всего.
            var plan = new (string Country, int Type, string Holiday, int Count)[]
            {
                ("Турция", 1, "пляжи", 8),
                ("Египет", 1, "пляжи", 4),
                ("Австрия", 2, "горнолыжные курорты", 12),
                ("Турция", 3, "города", 12),
                ("Норвегия", 4, "природа", 12),
                ("Чехия", 5, "санатории", 12)
            };
            var id = 1;
            foreach (var item in plan)
            {
                var country = countries.Single(c => c.Name == item.Country);
                var countryRegions = regions.Where(r => r.CountryId == country.Id).ToArray();
                for (var i = 0; i < item.Count; i++)
                {
                    hotels.Add(CreateHotel(id++, seed, country, countryRegions[i % countryRegions.Length], item.Type, item.Holiday, photos));
                }
            }

            return hotels;
        }

        var regionsByCountry = regions.GroupBy(r => r.CountryId).ToDictionary(g => g.Key, g => g.ToArray());
        var hotelId = 1;
        for (var i = 0; i < 50000; i++)
        {
            var country = countries[i % countries.Count];
            var countryRegions = regionsByCountry[country.Id];
            var region = countryRegions[i % countryRegions.Length];
            var type = 1 + (i % 5);
            var holiday = type switch
            {
                1 => "пляжи",
                2 => "горнолыжные курорты",
                3 => "города",
                4 => "природа",
                _ => "санатории"
            };
            hotels.Add(CreateHotel(hotelId++, seed, country, region, type, holiday, photos));
        }

        return hotels;
    }

    private static HotelRecord CreateHotel(
        int id,
        int seed,
        CountryItem country,
        RegionItem region,
        int type,
        string holiday,
        PhotoIndex photos)
    {
        var adj = HotelAdjectives[StableHash.Mod(seed, "adj:" + id, HotelAdjectives.Length)];
        var noun = HotelNouns[StableHash.Mod(seed, "noun:" + id, HotelNouns.Length)];
        var name = $"{adj} {noun} {region.Name} {id}";
        var roomCount = 3 + StableHash.Mod(seed, "rooms:" + id, 3);
        var rooms = RoomPool.Take(roomCount).ToArray();
        var lat = region.Latitude + (StableHash.Mod(seed, "lat:" + id, 200) - 100) / 10000.0;
        var lon = region.Longitude + (StableHash.Mod(seed, "lon:" + id, 200) - 100) / 10000.0;
        var category = 3 + StableHash.Mod(seed, "stars:" + id, 3);
        var rating = 3.0 + StableHash.Mod(seed, "rating:" + id, 20) / 10.0;
        var photoFiles = PhotoSet.SelectPhotos(photos, seed, id, holiday, country.PhotoRegion);
        return new HotelRecord
        {
            Id = id,
            Name = name,
            CountryId = country.Id,
            RegionId = region.Id,
            Type = type,
            Category = category,
            Rating = Math.Min(5, rating),
            Latitude = lat,
            Longitude = lon,
            HolidayType = holiday,
            RoomTypes = rooms,
            PhotoFiles = photoFiles
        };
    }
}
