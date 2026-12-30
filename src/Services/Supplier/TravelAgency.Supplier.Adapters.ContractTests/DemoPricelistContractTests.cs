using Microsoft.Extensions.Time.Testing;
using TravelAgency.Supplier.Adapters.DemoAggregator;
using TravelAgency.Supplier.Adapters.DemoPricelist;
using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Adapters.ContractTests;

/// <summary>ТК-1: demo-pricelist проходит общий набор контракта.</summary>
public sealed class DemoPricelistContractTests : SourceAdapterContractTests
{
    protected override ISourceAdapter CreateAdapter()
        => DemoPricelistAdapterFactory.Create();

    [Fact]
    public void Capabilities_MatchPricelistSlice_WithoutOnlineSearch()
    {
        var adapter = CreateAdapter();
        adapter.AdapterType.Should().Be("demo-pricelist");
        adapter.Capabilities.Should().Be(
            SourceCapabilities.Dictionaries | SourceCapabilities.Hotels
            | SourceCapabilities.PriceList | SourceCapabilities.Actualize);
        adapter.Capabilities.HasFlag(SourceCapabilities.OnlineSearch).Should().BeFalse();
        adapter.Capabilities.HasFlag(SourceCapabilities.HotOffers).Should().BeFalse();
    }

    [Fact]
    public async Task OnlineSearchAndHotOffers_ThrowNotSupported()
    {
        var adapter = CreateAdapter();
        var query = new SourceSearchQuery("10", "100", [], [], AnchorDay.AddDays(14), AnchorDay.AddDays(21), 7, 10, 2, [], ["AI"], 3);
        await adapter.Invoking(a => a.StartSearchAsync(query, CancellationToken.None))
            .Should().ThrowAsync<NotSupportedException>();
        await adapter.Invoking(a => a.PollSearchAsync(new SearchHandle("x", DemoPricelistAdapterFactory.AnchorInstant), CancellationToken.None))
            .Should().ThrowAsync<NotSupportedException>();
        await adapter.Invoking(a => a.GetHotOffersAsync(new HotOfferScope("10", "100"), CancellationToken.None))
            .Should().ThrowAsync<NotSupportedException>();
    }
}

public sealed class DemoPricelistScenarioTests
{
    [Fact]
    public async Task Tk1_DataDependsOnSeedAndClock_PriceListIsPaged_SharedHotelsDifferByCodeAndName()
    {
        var clock = DemoPricelistAdapterFactory.Clock();
        var left = DemoPricelistAdapterFactory.Create(clock, seed: 451);
        var right = DemoPricelistAdapterFactory.Create(clock, seed: 451);
        var other = DemoPricelistAdapterFactory.Create(clock, seed: 452);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        var leftHotels = await ReadHotelsAsync(left);
        var rightHotels = await ReadHotelsAsync(right);
        var otherHotels = await ReadHotelsAsync(other);
        rightHotels.Select(h => h.Code + h.Name).Should().Equal(leftHotels.Select(h => h.Code + h.Name));
        otherHotels.Select(h => h.Name).Should().NotEqual(leftHotels.Select(h => h.Name));

        var aggregator = DemoAggregatorAdapterFactory.Create(clock);
        var aggregatorHotels = await ReadHotelsAsync(aggregator);
        leftHotels.Select(h => h.Code).Should().NotIntersectWith(aggregatorHotels.Select(h => h.Code));
        leftHotels.Select(h => h.Name).Should().NotIntersectWith(aggregatorHotels.Select(h => h.Name));
        leftHotels.Should().Contain(h => aggregatorHotels.Any(a => NamesClose(a.Name, h.Name)));

        var firstPage = await left.GetPriceListAsync(new PriceListScope("10", "100", today.AddDays(14), today.AddDays(21)), null, CancellationToken.None);
        firstPage.Offers.Should().NotBeEmpty();
        firstPage.Offers.Count.Should().BeLessThanOrEqualTo(25);
        firstPage.NextCursor.Should().NotBeNullOrWhiteSpace();
        firstPage.Offers.Should().Contain(o => o.Adults == 2 && o.ChildAges.Count == 0);
        firstPage.Offers.Should().OnlyContain(o => o.DepartureDate >= today);

        var countries = await ReadDictionaryAsync(left, DictionaryKind.Countries);
        var aggregatorCountries = await ReadDictionaryAsync(aggregator, DictionaryKind.Countries);
        countries.Select(c => c.Name).Should().BeEquivalentTo(aggregatorCountries.Select(c => c.Name));
        countries.Select(c => c.Code).Should().NotIntersectWith(aggregatorCountries.Select(c => c.Code));
    }

    [Fact]
    public async Task Tk1_DepartureDatesFollowToday()
    {
        var clock = new MutableClock(DemoPricelistAdapterFactory.AnchorInstant);
        var adapter = DemoPricelistAdapterFactory.Create(clock);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var first = await OfferDatesAsync(adapter, today);
        first.Should().NotBeEmpty();

        clock.SetUtcNow(DemoPricelistAdapterFactory.AnchorInstant.AddDays(5));
        var shiftedToday = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var shifted = await OfferDatesAsync(adapter, shiftedToday);
        shifted.Min().Should().Be(first.Min().AddDays(5));
    }

    private static bool NamesClose(string left, string right)
        => right.StartsWith(left, StringComparison.Ordinal) || left.StartsWith(right, StringComparison.Ordinal);

    private static async Task<List<SourceHotel>> ReadHotelsAsync(ISourceAdapter adapter)
    {
        var hotels = new List<SourceHotel>();
        string? cursor = null;
        do
        {
            var page = await adapter.GetHotelsAsync(null, cursor, CancellationToken.None);
            hotels.AddRange(page.Items);
            cursor = page.NextCursor;
        } while (!string.IsNullOrEmpty(cursor));

        return hotels;
    }

    private static async Task<List<DictionaryItem>> ReadDictionaryAsync(ISourceAdapter adapter, DictionaryKind kind)
    {
        var items = new List<DictionaryItem>();
        string? cursor = null;
        do
        {
            var page = await adapter.GetDictionaryAsync(kind, cursor, CancellationToken.None);
            items.AddRange(page.Items);
            cursor = page.NextCursor;
        } while (!string.IsNullOrEmpty(cursor));

        return items;
    }

    private static async Task<List<DateOnly>> OfferDatesAsync(ISourceAdapter adapter, DateOnly today)
    {
        var dates = new List<DateOnly>();
        string? cursor = null;
        do
        {
            var page = await adapter.GetPriceListAsync(new PriceListScope("10", "100", today.AddDays(14), today.AddDays(16)), cursor, CancellationToken.None);
            dates.AddRange(page.Offers.Select(o => o.DepartureDate));
            cursor = page.NextCursor;
        } while (!string.IsNullOrEmpty(cursor));

        return dates.Distinct().OrderBy(d => d).ToList();
    }
}

internal static class DemoPricelistAdapterFactory
{
    public static readonly DateTimeOffset AnchorInstant = new(2026, 3, 10, 10, 0, 0, TimeSpan.Zero);

    public static FakeTimeProvider Clock(DateTimeOffset? instant = null)
        => new(instant ?? AnchorInstant);

    public static DemoPricelistAdapter Create(
        TimeProvider? clock = null,
        int seed = DemoPricelistOptions.DefaultSeed,
        int latencyMs = 0,
        double errorShare = 0)
        => new(
            new DemoPricelistOptions
            {
                Seed = seed,
                ResponseLatencyMs = latencyMs,
                ErrorShare = errorShare
            },
            clock ?? Clock());
}
