namespace TravelAgency.Supplier.Adapters.DemoPricelist;

/// <summary>Локальная выгрузка в духе публичного прайса Biblio Globus: справочники, отели, цены, стопы.</summary>
internal sealed class DemoPricelistExport
{
    public required IReadOnlyList<BgCountry> Countries { get; init; }
    public required IReadOnlyList<BgCity> Cities { get; init; }
    public required IReadOnlyList<BgDepartureCity> DepartureCities { get; init; }
    public required IReadOnlyList<BgMeal> Meals { get; init; }
    public required IReadOnlyList<BgOperator> Operators { get; init; }
    public required IReadOnlyList<BgHotel> Hotels { get; init; }
}

internal sealed record BgCountry(string Id, string Name);
internal sealed record BgCity(string Id, string Name, string CountryId);
internal sealed record BgDepartureCity(string Id, string Name);
internal sealed record BgMeal(string Id, string Name);
internal sealed record BgOperator(string Id, string Name);
internal sealed record BgHotel(
    string Id,
    string Name,
    string CountryId,
    string CityId,
    int Stars,
    double? Latitude,
    double? Longitude,
    string? SharedAggregatorCode);

internal sealed record BgPriceRow(
    string HotelId,
    string OperatorId,
    string DepartureCityId,
    DateOnly DateBeg,
    int Nights,
    int Adults,
    IReadOnlyList<int> ChildAges,
    string Room,
    string RoomCode,
    string MealId,
    decimal Price,
    bool HotelStop,
    bool FlightStop,
    bool InstantConfirm,
    bool FlightIncluded);
