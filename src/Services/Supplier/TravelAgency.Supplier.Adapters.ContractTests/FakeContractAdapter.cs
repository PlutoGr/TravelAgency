using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Adapters.ContractTests;

/// <summary>Детерминированный переходник для проверки набора контракта.</summary>
public sealed class FakeContractAdapter : ISourceAdapter
{
    public string AdapterType => "fake-contract";

    public SourceCapabilities Capabilities =>
        SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
        | SourceCapabilities.PriceList | SourceCapabilities.Actualize | SourceCapabilities.HotOffers;

    public Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct)
        => Task.FromResult(new DictionaryPage(
            [new DictionaryItem("TR", "Турция", null, new Dictionary<string, string>())], null));

    public Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
        => Task.FromResult(new HotelPage(
            [new SourceHotel("H1", "Demo Hotel", countryCode ?? "TR", "ANT", 5, 36.8, 30.7)], null));

    public Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
        => Task.FromResult(new SearchHandle("search-1", new DateTimeOffset(2026, 3, 10, 9, 0, 0, TimeSpan.Zero)));

    public Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
        => Task.FromResult(new SearchPoll(100, true, [SampleOffer()], null));

    public Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
        => Task.FromResult(new PriceListPage([SampleOffer()], null));

    public Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
        => Task.FromResult(new HotOfferPage([SampleOffer()]));

    public Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
        => Task.FromResult(new ActualizeResult(ActualizeStatus.Confirmed, SampleOffer(), [], [], 1000m, "RUB"));

    public Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
        => Task.FromResult(new SourceHealth(true, null));

    private static SourceOffer SampleOffer() => new(
        "offer-1", "OP", "H1", "MOW", SourceAdapterContractTests.AnchorDay.AddDays(14), 7,
        2, [], "Standard", "STD", "2ADL", "AI", true, 1000m, "RUB", 1000m,
        Availability.Available, Availability.Available, Availability.Available, true, null);
}

public sealed class FakeContractAdapterTests : SourceAdapterContractTests
{
    protected override ISourceAdapter CreateAdapter() => new FakeContractAdapter();
}
