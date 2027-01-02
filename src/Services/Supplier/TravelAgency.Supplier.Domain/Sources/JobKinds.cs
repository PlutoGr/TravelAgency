namespace TravelAgency.Supplier.Domain.Sources;

public static class JobKinds
{
    public const string Dictionaries = "dictionaries";
    public const string Hotels = "hotels";
    public const string PriceFrom = "price_from";
    public const string HotOffers = "hot_offers";
    public const string Health = "health";
    public const string HotelDetails = "hotel_details";

    public static readonly IReadOnlyList<string> All =
        [Dictionaries, Hotels, PriceFrom, HotOffers, Health, HotelDetails];

    public static bool IsKnown(string? kind)
        => kind is not null && All.Contains(kind, StringComparer.Ordinal);
}
