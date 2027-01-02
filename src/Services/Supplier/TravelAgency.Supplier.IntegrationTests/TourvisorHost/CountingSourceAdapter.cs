using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.IntegrationTests.TourvisorHost;

public sealed class CountingSourceAdapter(ISourceAdapter inner) : ISourceAdapter
{
    public int HotelDetailsCalls;
    public int TourDetailsCalls;
    public int StartSearchCalls;

    public string AdapterType => inner.AdapterType;
    public SourceCapabilities Capabilities => inner.Capabilities;

    public void ResetCounts()
    {
        HotelDetailsCalls = 0;
        TourDetailsCalls = 0;
        StartSearchCalls = 0;
    }

    public Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct)
        => inner.GetDictionaryAsync(kind, cursor, ct);

    public Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
        => inner.GetHotelsAsync(countryCode, cursor, ct);

    public Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
    {
        Interlocked.Increment(ref StartSearchCalls);
        return inner.StartSearchAsync(query, ct);
    }

    public Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
        => inner.PollSearchAsync(handle, ct);

    public Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
        => inner.GetPriceListAsync(scope, cursor, ct);

    public Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
        => inner.GetHotOffersAsync(scope, ct);

    public Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
        => inner.ActualizeAsync(offer, ct);

    public Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
        => inner.CheckHealthAsync(ct);

    public Task<HotelDetails> GetHotelDetailsAsync(string hotelCode, CancellationToken ct)
    {
        Interlocked.Increment(ref HotelDetailsCalls);
        return inner.GetHotelDetailsAsync(hotelCode, ct);
    }

    public Task<TourDetails> GetTourAsync(SourceOfferRef tourRef, CancellationToken ct)
    {
        Interlocked.Increment(ref TourDetailsCalls);
        return inner.GetTourAsync(tourRef, ct);
    }

    public Task<SearchHandle> ContinueSearchAsync(SearchHandle handle, CancellationToken ct)
        => inner.ContinueSearchAsync(handle, ct);

    public int EstimateSearchStarts(SourceSearchQuery query) => inner.EstimateSearchStarts(query);
}
