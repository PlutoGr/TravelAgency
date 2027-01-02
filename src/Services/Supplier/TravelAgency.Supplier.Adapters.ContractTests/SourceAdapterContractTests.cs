using FluentAssertions;
using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Adapters.ContractTests;

/// <summary>
/// Общий набор проверок контракта переходника. Каждый переходник наследует этот класс.
/// Даты берутся из фиксированной точки, текущее время не используется.
/// </summary>
public abstract class SourceAdapterContractTests
{
    public static readonly DateOnly AnchorDay = new(2026, 3, 10);

    protected abstract ISourceAdapter CreateAdapter();

    [Fact]
    public void AdapterType_IsStableAndNotEmpty()
    {
        var adapter = CreateAdapter();
        adapter.AdapterType.Should().NotBeNullOrWhiteSpace();
        adapter.AdapterType.Should().Be(CreateAdapter().AdapterType);
    }

    [Fact]
    public async Task UnsupportedMethods_ThrowNotSupported()
    {
        var adapter = CreateAdapter();
        var ct = CancellationToken.None;

        if (!adapter.Capabilities.HasFlag(SourceCapabilities.Dictionaries))
            await adapter.Invoking(a => a.GetDictionaryAsync(DictionaryKind.Countries, null, ct))
                .Should().ThrowAsync<NotSupportedException>();
        if (!adapter.Capabilities.HasFlag(SourceCapabilities.Hotels))
            await adapter.Invoking(a => a.GetHotelsAsync(null, null, ct))
                .Should().ThrowAsync<NotSupportedException>();
        if (!adapter.Capabilities.HasFlag(SourceCapabilities.OnlineSearch))
        {
            await adapter.Invoking(a => a.StartSearchAsync(SampleQuery(), ct))
                .Should().ThrowAsync<NotSupportedException>();
            await adapter.Invoking(a => a.PollSearchAsync(new SearchHandle("x", new DateTimeOffset(2026, 3, 10, 8, 0, 0, TimeSpan.Zero)), ct))
                .Should().ThrowAsync<NotSupportedException>();
        }

        if (!adapter.Capabilities.HasFlag(SourceCapabilities.PriceList))
            await adapter.Invoking(a => a.GetPriceListAsync(new PriceListScope("MOW", "TR", AnchorDay, AnchorDay.AddDays(7)), null, ct))
                .Should().ThrowAsync<NotSupportedException>();
        if (!adapter.Capabilities.HasFlag(SourceCapabilities.HotOffers))
            await adapter.Invoking(a => a.GetHotOffersAsync(new HotOfferScope("MOW", "TR"), ct))
                .Should().ThrowAsync<NotSupportedException>();
        if (!adapter.Capabilities.HasFlag(SourceCapabilities.Actualize))
            await adapter.Invoking(a => a.ActualizeAsync(new SourceOfferRef("ref"), ct))
                .Should().ThrowAsync<NotSupportedException>();
        if (!adapter.Capabilities.HasFlag(SourceCapabilities.HotelDetails))
            await adapter.Invoking(a => a.GetHotelDetailsAsync("H1", ct))
                .Should().ThrowAsync<NotSupportedException>();
        if (!adapter.Capabilities.HasFlag(SourceCapabilities.TourDetails))
            await adapter.Invoking(a => a.GetTourAsync(new SourceOfferRef("ref"), ct))
                .Should().ThrowAsync<NotSupportedException>();
    }

    [Fact]
    public async Task SupportedMethods_ReturnContractShapes()
    {
        var adapter = CreateAdapter();
        var ct = CancellationToken.None;

        var health = await adapter.CheckHealthAsync(ct);
        health.Should().NotBeNull();

        if (adapter.Capabilities.HasFlag(SourceCapabilities.Dictionaries))
        {
            var page = await adapter.GetDictionaryAsync(DictionaryKind.Countries, null, ct);
            page.Items.Should().NotBeNull();
            page.Items.Should().OnlyContain(i => !string.IsNullOrWhiteSpace(i.Code) && !string.IsNullOrWhiteSpace(i.Name));
        }

        if (adapter.Capabilities.HasFlag(SourceCapabilities.Hotels))
        {
            var page = await adapter.GetHotelsAsync("TR", null, ct);
            page.Items.Should().NotBeNull();
            page.Items.Should().OnlyContain(h => !string.IsNullOrWhiteSpace(h.Code) && !string.IsNullOrWhiteSpace(h.Name));
        }

        if (adapter.Capabilities.HasFlag(SourceCapabilities.OnlineSearch))
        {
            var handle = await adapter.StartSearchAsync(SampleQuery(), ct);
            handle.SourceSearchId.Should().NotBeNullOrWhiteSpace();
            var poll = await adapter.PollSearchAsync(handle, ct);
            poll.ProgressPercent.Should().BeInRange(0, 100);
            AssertOffers(poll.Offers);
        }

        if (adapter.Capabilities.HasFlag(SourceCapabilities.PriceList))
        {
            var page = await adapter.GetPriceListAsync(new PriceListScope("MOW", "TR", AnchorDay.AddDays(14), AnchorDay.AddDays(21)), null, ct);
            AssertOffers(page.Offers);
        }

        if (adapter.Capabilities.HasFlag(SourceCapabilities.HotOffers))
        {
            var page = await adapter.GetHotOffersAsync(new HotOfferScope("MOW", "TR"), ct);
            AssertOffers(page.Offers);
        }

        if (adapter.Capabilities.HasFlag(SourceCapabilities.Actualize))
        {
            var result = await adapter.ActualizeAsync(new SourceOfferRef("offer-1"), ct);
            result.Status.Should().BeDefined();
        }

        if (adapter.Capabilities.HasFlag(SourceCapabilities.HotelDetails))
        {
            var details = await adapter.GetHotelDetailsAsync("H1", ct);
            details.HotelCode.Should().NotBeNullOrWhiteSpace();
            details.RoomTypes.Should().NotBeNull();
            details.PhotoUrls.Should().NotBeNull();
        }

        if (adapter.Capabilities.HasFlag(SourceCapabilities.TourDetails))
        {
            var tour = await adapter.GetTourAsync(new SourceOfferRef("offer-1"), ct);
            tour.TourRef.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public async Task AdapterErrors_AreOnlyContractKinds()
    {
        var adapter = CreateAdapter();
        try
        {
            await adapter.CheckHealthAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            ex.Should().Match(e =>
                e is SourceUnavailableException || e is SourceRateLimitedException || e is SourceContractException);
        }
    }

    private static SourceSearchQuery SampleQuery() => new(
        "MOW", "TR", [], [], AnchorDay.AddDays(14), AnchorDay.AddDays(21),
        7, 10, 2, [], ["AI"], 3);

    private static void AssertOffers(IReadOnlyList<SourceOffer> offers)
    {
        offers.Should().NotBeNull();
        foreach (var offer in offers)
        {
            offer.SourceOfferRef.Should().NotBeNullOrWhiteSpace();
            offer.HotelCode.Should().NotBeNullOrWhiteSpace();
            offer.Currency.Should().NotBeNullOrWhiteSpace();
            offer.DepartureDate.Should().NotBe(default);
            offer.Nights.Should().BePositive();
            offer.Adults.Should().BePositive();
        }
    }
}
