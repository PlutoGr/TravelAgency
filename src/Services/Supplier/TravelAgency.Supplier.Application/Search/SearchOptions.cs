namespace TravelAgency.Supplier.Application.Search;

public sealed class SearchOptions
{
    public const string SectionName = "SupplierSearch";

    public int SessionMinutes { get; set; } = 15;
    public int HotSessionLimit { get; set; } = 200;
    public int PollIntervalMs { get; set; } = 2000;
    public int PageSize { get; set; } = 20;
    public int ActualizeCacheMinutes { get; set; } = 10;
    public int OfferFreshnessMinutes { get; set; } = 10;
    public int ActualizePerMinute { get; set; } = 10;
    public int MaxDepartureDays { get; set; } = 365;
}
