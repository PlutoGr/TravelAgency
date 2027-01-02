namespace TravelAgency.TourvisorFake.API.Catalog;

internal sealed class CatalogSnapshot
{
    public required IReadOnlyList<DepartureItem> Departures { get; init; }
    public required IReadOnlyList<CountryItem> Countries { get; init; }
    public required IReadOnlyList<RegionItem> Regions { get; init; }
    public required IReadOnlyList<OperatorItem> Operators { get; init; }
    public required IReadOnlyList<MealItem> Meals { get; init; }
    public required IReadOnlyList<ArrivalItem> Arrivals { get; init; }
    public required IReadOnlyList<SubRegionItem> SubRegions { get; init; }
    public required IReadOnlyList<CurrencyItem> Currencies { get; init; }
    public required IReadOnlyList<HotelTypeItem> HotelTypes { get; init; }
    public required IReadOnlyList<HotelRecord> Hotels { get; init; }
    public required IReadOnlyDictionary<int, HotelRecord> HotelsById { get; init; }
    public required IReadOnlyDictionary<int, CountryItem> CountriesById { get; init; }
    public required IReadOnlyDictionary<int, RegionItem> RegionsById { get; init; }
    public required IReadOnlyDictionary<int, DepartureItem> DeparturesById { get; init; }
    public required IReadOnlyDictionary<int, OperatorItem> OperatorsById { get; init; }
    public required IReadOnlyDictionary<int, MealItem> MealsById { get; init; }
    public required PhotoIndex Photos { get; init; }
    public required bool Reduced { get; init; }
    public required int Seed { get; init; }
}

internal sealed record DepartureItem(int Id, string Name, string NameGenitive, int DepartureCountryId);
internal sealed record CountryItem(int Id, string Name, string PhotoRegion);
internal sealed record RegionItem(int Id, int CountryId, string Name, double Latitude, double Longitude);
internal sealed record OperatorItem(int Id, string Name, string FullName, string RussianName);
internal sealed record MealItem(int Id, string Name, string FullName, string RussianName, string FullRussianName);
internal sealed record ArrivalItem(int Id, int CountryId, string Name, string AirportCode);
internal sealed record SubRegionItem(int Id, int RegionId, string Name);
internal sealed record CurrencyItem(string Id, string Name);
internal sealed record HotelTypeItem(int Id, string Name);

internal sealed class HotelRecord
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required int CountryId { get; init; }
    public required int RegionId { get; init; }
    public required int Type { get; init; }
    public required int Category { get; init; }
    public required double Rating { get; init; }
    public required double Latitude { get; init; }
    public required double Longitude { get; init; }
    public required string HolidayType { get; init; }
    public required IReadOnlyList<string> RoomTypes { get; init; }
    public required IReadOnlyList<string> PhotoFiles { get; init; }
}

internal sealed class PhotoManifestEntry
{
    public string FileName { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string License { get; set; } = string.Empty;
    public string? LicenseUrl { get; set; }
    public string? Author { get; set; }
    public string? Attribution { get; set; }
    public string HolidayType { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string? CreationMethod { get; set; }
}

internal sealed class PhotoIndex
{
    public required string SetDirectory { get; init; }
    public required IReadOnlyList<PhotoManifestEntry> Entries { get; init; }
    public required IReadOnlyDictionary<string, PhotoManifestEntry> ByFileName { get; init; }
}
