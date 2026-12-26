using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Adapters.DemoAggregator;

/// <summary>Условный каталог в духе справочников агрегатора: коды стабильны, даты считаются от «сегодня».</summary>
internal sealed class DemoAggregatorCatalog
{
    public const int PageSize = 40;

    public required IReadOnlyList<DictionaryItem> Countries { get; init; }
    public required IReadOnlyList<DictionaryItem> Resorts { get; init; }
    public required IReadOnlyList<DictionaryItem> DepartureCities { get; init; }
    public required IReadOnlyList<DictionaryItem> Meals { get; init; }
    public required IReadOnlyList<DictionaryItem> Operators { get; init; }
    public required IReadOnlyList<DictionaryItem> HotelCategories { get; init; }
    public required IReadOnlyList<DictionaryItem> Currencies { get; init; }
    public required IReadOnlyList<SourceHotel> Hotels { get; init; }
    public required IReadOnlyDictionary<string, SourceHotel> HotelsByCode { get; init; }

    public static DemoAggregatorCatalog Build(int seed)
    {
        var countries = new[]
        {
            Item("TR", "Турция"),
            Item("EG", "Египет"),
            Item("TH", "Таиланд"),
            Item("AE", "ОАЭ"),
            Item("MV", "Мальдивы"),
            Item("CY", "Кипр")
        };

        var resortNames = new Dictionary<string, string[]>
        {
            ["TR"] = ["Анталья", "Кемер", "Белек", "Сиде", "Аланья"],
            ["EG"] = ["Хургада", "Шарм", "Макади", "Сахл", "Марса"],
            ["TH"] = ["Пхукет", "Паттайя", "Самуи", "Краби", "Пхипхи"],
            ["AE"] = ["Дубай", "Шарджа", "Аджман", "Фуджейра", "АбуДаби"],
            ["MV"] = ["Мале", "Ари", "Баа", "Лавиани", "Адду"],
            ["CY"] = ["АйяНапа", "Лимассол", "Пафос", "Ларнака", "Протарас"]
        };

        var resorts = new List<DictionaryItem>();
        foreach (var country in countries)
        {
            for (var i = 0; i < 5; i++)
            {
                var code = country.Code + (i + 1);
                resorts.Add(new DictionaryItem(code, resortNames[country.Code][i], country.Code, EmptyExtra()));
            }
        }

        var cities = new[]
        {
            Item("MOW", "Москва"),
            Item("LED", "СанктПетербург"),
            Item("SVX", "Екатеринбург")
        };

        var meals = new[]
        {
            Item("RO", "Без питания"),
            Item("BB", "Завтрак"),
            Item("HB", "Полупансион"),
            Item("FB", "Полный пансион"),
            Item("AI", "Все включено"),
            Item("UAI", "Ультра все включено")
        };

        var operators = Enumerable.Range(1, 8)
            .Select(i => Item("OP" + i, "Оператор " + i))
            .ToArray();

        var categories = new[]
        {
            Item("3", "Три звезды"),
            Item("4", "Четыре звезды"),
            Item("5", "Пять звезд")
        };

        var currencies = new[]
        {
            Item("RUB", "Рубль"),
            Item("USD", "Доллар"),
            Item("EUR", "Евро")
        };

        var hotels = new List<SourceHotel>(300);
        var hotelIndex = 0;
        foreach (var country in countries)
        {
            var countryResorts = resorts.Where(r => r.ParentCode == country.Code).ToArray();
            for (var i = 0; i < 50; i++)
            {
                hotelIndex++;
                var resort = countryResorts[i % countryResorts.Length];
                var stars = 3 + StableHash.Mod(seed, "stars:" + hotelIndex, 3);
                var lat = 20 + StableHash.Mod(seed, "lat:" + hotelIndex, 2000) / 100.0;
                var lon = 30 + StableHash.Mod(seed, "lon:" + hotelIndex, 2000) / 100.0;
                hotels.Add(new SourceHotel(
                    "H" + hotelIndex.ToString("000"),
                    "Отель " + country.Code + " " + (i + 1) + " s" + seed,
                    country.Code,
                    resort.Code,
                    stars,
                    lat,
                    lon));
            }
        }

        return new DemoAggregatorCatalog
        {
            Countries = countries,
            Resorts = resorts,
            DepartureCities = cities,
            Meals = meals,
            Operators = operators,
            HotelCategories = categories,
            Currencies = currencies,
            Hotels = hotels,
            HotelsByCode = hotels.ToDictionary(h => h.Code, StringComparer.Ordinal)
        };
    }

    public IReadOnlyList<DictionaryItem> Dictionary(DictionaryKind kind) => kind switch
    {
        DictionaryKind.Countries => Countries,
        DictionaryKind.Resorts => Resorts,
        DictionaryKind.DepartureCities => DepartureCities,
        DictionaryKind.Meals => Meals,
        DictionaryKind.Operators => Operators,
        DictionaryKind.HotelCategories => HotelCategories,
        DictionaryKind.Currencies => Currencies,
        _ => throw new SourceContractException("Неизвестный вид справочника.")
    };

    private static DictionaryItem Item(string code, string name)
        => new(code, name, null, EmptyExtra());

    private static IReadOnlyDictionary<string, string> EmptyExtra()
        => new Dictionary<string, string>();
}
