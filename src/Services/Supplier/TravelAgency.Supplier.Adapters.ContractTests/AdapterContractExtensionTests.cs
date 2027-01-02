using TravelAgency.Supplier.Adapters.DemoAggregator;
using TravelAgency.Supplier.Adapters.DemoPricelist;
using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Adapters.ContractTests;

/// <summary>ТК-1, ТК-2 и ТК-4: расширение контракта переходника.</summary>
public sealed class AdapterContractExtensionTests
{
    [Fact]
    public async Task Tk1_LegacyAdapter_NewMethodsThrow_OldMethodsStayAvailable()
    {
        ISourceAdapter adapter = new LegacyOnlyAdapter();

        await adapter.Invoking(a => a.GetHotelDetailsAsync("H1", CancellationToken.None))
            .Should().ThrowAsync<NotSupportedException>();
        await adapter.Invoking(a => a.GetTourAsync(new SourceOfferRef("tour-1"), CancellationToken.None))
            .Should().ThrowAsync<NotSupportedException>();

        var health = await adapter.CheckHealthAsync(CancellationToken.None);
        health.Ok.Should().BeTrue();
        var hotels = await adapter.GetHotelsAsync(null, null, CancellationToken.None);
        hotels.Items.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Tk2_DemoAdapters_KeepOldCapabilities_NewMethodsThrow()
    {
        ISourceAdapter aggregator = DemoAggregatorAdapterFactory.Create();
        ISourceAdapter pricelist = DemoPricelistAdapterFactory.Create();

        aggregator.Capabilities.Should().Be(
            SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
            | SourceCapabilities.Actualize | SourceCapabilities.HotOffers);
        aggregator.Capabilities.HasFlag(SourceCapabilities.PriceList).Should().BeFalse();
        aggregator.Capabilities.HasFlag(SourceCapabilities.HotelDetails).Should().BeFalse();
        aggregator.Capabilities.HasFlag(SourceCapabilities.TourDetails).Should().BeFalse();

        pricelist.Capabilities.Should().Be(
            SourceCapabilities.Dictionaries | SourceCapabilities.Hotels
            | SourceCapabilities.PriceList | SourceCapabilities.Actualize);
        pricelist.Capabilities.HasFlag(SourceCapabilities.OnlineSearch).Should().BeFalse();
        pricelist.Capabilities.HasFlag(SourceCapabilities.HotOffers).Should().BeFalse();
        pricelist.Capabilities.HasFlag(SourceCapabilities.HotelDetails).Should().BeFalse();
        pricelist.Capabilities.HasFlag(SourceCapabilities.TourDetails).Should().BeFalse();

        var countries = await aggregator.GetDictionaryAsync(DictionaryKind.Countries, null, CancellationToken.None);
        countries.Items.Should().NotBeEmpty();
        var hotels = await aggregator.GetHotelsAsync("TR", null, CancellationToken.None);
        hotels.Items.Should().NotBeEmpty();
        var handle = await aggregator.StartSearchAsync(SampleQuery(), CancellationToken.None);
        handle.SourceSearchId.Should().NotBeNullOrWhiteSpace();

        var meals = await pricelist.GetDictionaryAsync(DictionaryKind.Meals, null, CancellationToken.None);
        meals.Items.Should().NotBeEmpty();
        var today = SourceAdapterContractTests.AnchorDay;
        var price = await pricelist.GetPriceListAsync(
            new PriceListScope("10", "100", today.AddDays(14), today.AddDays(21)), null, CancellationToken.None);
        price.Offers.Should().NotBeNull();

        await aggregator.Invoking(a => a.GetHotelDetailsAsync("H1", CancellationToken.None))
            .Should().ThrowAsync<NotSupportedException>();
        await aggregator.Invoking(a => a.GetTourAsync(new SourceOfferRef("t"), CancellationToken.None))
            .Should().ThrowAsync<NotSupportedException>();
        await pricelist.Invoking(a => a.GetHotelDetailsAsync("H1", CancellationToken.None))
            .Should().ThrowAsync<NotSupportedException>();
        await pricelist.Invoking(a => a.GetTourAsync(new SourceOfferRef("t"), CancellationToken.None))
            .Should().ThrowAsync<NotSupportedException>();
    }

    [Fact]
    public async Task Tk4_DetailsAdapter_ReturnsData_EmptyAndUnknownAreContractErrors()
    {
        ISourceAdapter adapter = new DetailsContractAdapter();

        var details = await adapter.GetHotelDetailsAsync("H100", CancellationToken.None);
        details.Description.Should().Be("Описание тестового отеля");
        details.Latitude.Should().Be(36.8);
        details.Longitude.Should().Be(30.7);
        details.RoomTypes.Should().ContainSingle(r => r.Code == "STD" && r.Name == "Стандарт");
        details.PhotoUrls.Should().Equal("https://source.example/h100-1.jpg");

        var tour = await adapter.GetTourAsync(new SourceOfferRef("tour-100"), CancellationToken.None);
        tour.TourRef.Should().Be("tour-100");
        tour.Offer.Should().NotBeNull();
        tour.Offer!.HotelCode.Should().Be("H100");

        await adapter.Invoking(a => a.GetHotelDetailsAsync("", CancellationToken.None))
            .Should().ThrowAsync<SourceContractException>();
        await adapter.Invoking(a => a.GetHotelDetailsAsync("missing", CancellationToken.None))
            .Should().ThrowAsync<SourceContractException>();
        await adapter.Invoking(a => a.GetTourAsync(new SourceOfferRef(""), CancellationToken.None))
            .Should().ThrowAsync<SourceContractException>();
        await adapter.Invoking(a => a.GetTourAsync(new SourceOfferRef("missing"), CancellationToken.None))
            .Should().ThrowAsync<SourceContractException>();
    }

    private static SourceSearchQuery SampleQuery() => new(
        "MOW", "TR", [], [], SourceAdapterContractTests.AnchorDay.AddDays(14),
        SourceAdapterContractTests.AnchorDay.AddDays(21), 7, 10, 2, [], ["AI"], 3);
}

/// <summary>Переходник только со старым контрактом: новые методы берутся из реализации по умолчанию.</summary>
file sealed class LegacyOnlyAdapter : ISourceAdapter
{
    public string AdapterType => "legacy-only";
    public SourceCapabilities Capabilities =>
        SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
        | SourceCapabilities.Actualize;

    public Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct)
        => Task.FromResult(new DictionaryPage([new DictionaryItem("TR", "Турция", null, new Dictionary<string, string>())], null));

    public Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
        => Task.FromResult(new HotelPage([new SourceHotel("H1", "Отель", "TR", "ANT", 5, 36.8, 30.7)], null));

    public Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
        => Task.FromResult(new SearchHandle("s", new DateTimeOffset(2026, 3, 10, 9, 0, 0, TimeSpan.Zero)));

    public Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
        => Task.FromResult(new SearchPoll(100, true, [], null));

    public Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
        => Task.FromResult(new ActualizeResult(ActualizeStatus.Confirmed, null, [], [], null, null));

    public Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
        => Task.FromResult(new SourceHealth(true, null));
}

file sealed class DetailsContractAdapter : ISourceAdapter
{
    public string AdapterType => "details-contract";
    public SourceCapabilities Capabilities =>
        SourceCapabilities.HotelDetails | SourceCapabilities.TourDetails | SourceCapabilities.Hotels;

    public Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
        => Task.FromResult(new HotelPage([new SourceHotel("H100", "Отель", "TR", "ANT", 5, 36.8, 30.7)], null));

    public Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
        => Task.FromResult(new SourceHealth(true, null));

    public Task<HotelDetails> GetHotelDetailsAsync(string hotelCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(hotelCode) || hotelCode != "H100")
            throw new SourceContractException("Код отеля пуст или неизвестен.");
        return Task.FromResult(new HotelDetails(
            "H100", "Описание тестового отеля", 36.8, 30.7,
            [new HotelRoomType("STD", "Стандарт")],
            ["https://source.example/h100-1.jpg"]));
    }

    public Task<TourDetails> GetTourAsync(SourceOfferRef tourRef, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tourRef.Value) || tourRef.Value != "tour-100")
            throw new SourceContractException("Ссылка тура пуста или неизвестна.");
        var offer = new SourceOffer(
            "tour-100", "OP", "H100", "MOW", SourceAdapterContractTests.AnchorDay.AddDays(14), 7,
            2, [], "Стандарт", "STD", "2ADL", "AI", true, 80_000, "RUB", 80_000,
            Availability.Available, Availability.Available, Availability.Available, true, null);
        return Task.FromResult(new TourDetails("tour-100", offer, "Данные тура"));
    }
}
