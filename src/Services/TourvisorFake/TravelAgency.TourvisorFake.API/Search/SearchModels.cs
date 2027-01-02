namespace TravelAgency.TourvisorFake.API.Search;

internal sealed class SearchQuery
{
    public required int DepartureId { get; init; }
    public required int CountryId { get; init; }
    public required DateOnly DateFrom { get; init; }
    public required DateOnly DateTo { get; init; }
    public required int NightsFrom { get; init; }
    public required int NightsTo { get; init; }
    public required int Adults { get; init; }
    public required IReadOnlyList<int> ChildAges { get; init; }
    public int? Meal { get; init; }
    public int? HotelCategory { get; init; }
    public IReadOnlyList<int>? HotelTypes { get; init; }
    public IReadOnlyList<int>? HotelIds { get; init; }
    public IReadOnlyList<int>? HotelServices { get; init; }
    public int? HotelRating { get; init; }
    public int? ArrivalId { get; init; }
    public IReadOnlyList<int>? RegionIds { get; init; }
    public IReadOnlyList<int>? SubregionIds { get; init; }
    public IReadOnlyList<int>? OperatorIds { get; init; }
    public int? PriceFrom { get; init; }
    public int? PriceTo { get; init; }
    public required string Currency { get; init; }
    public required bool OnlyCharter { get; init; }
    public bool OnlyDirect { get; init; }
}

internal sealed class SearchSession
{
    public required int SearchId { get; init; }
    public required SearchQuery Query { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
}

internal sealed class TourKey
{
    public required int TourId { get; init; }
    public required int HotelId { get; init; }
    public required int OperatorId { get; init; }
    public required int DepartureId { get; init; }
    public required DateOnly Date { get; init; }
    public required int Nights { get; init; }
    public required int MealId { get; init; }
    public required int RoomIndex { get; init; }
    public required int Adults { get; init; }
    public required int Childs { get; init; }
    public required int Price { get; init; }
    public required string Currency { get; init; }
    public required bool IsCharter { get; init; }
}

internal sealed class GeneratedTour
{
    public required TourKey Key { get; init; }
    public required string RoomType { get; init; }
}
