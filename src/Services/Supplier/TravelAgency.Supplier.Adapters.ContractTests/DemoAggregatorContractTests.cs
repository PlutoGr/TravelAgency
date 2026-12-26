using Microsoft.Extensions.Time.Testing;
using TravelAgency.Supplier.Adapters.DemoAggregator;
using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Adapters.ContractTests;

/// <summary>ТК-1: demo-aggregator проходит общий набор контракта.</summary>
public sealed class DemoAggregatorContractTests : SourceAdapterContractTests
{
    protected override ISourceAdapter CreateAdapter()
        => DemoAggregatorAdapterFactory.Create();

    [Fact]
    public void Capabilities_MatchAggregatorSlice_WithoutPriceList()
    {
        var adapter = CreateAdapter();
        adapter.AdapterType.Should().Be("demo-aggregator");
        adapter.Capabilities.Should().Be(
            SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
            | SourceCapabilities.Actualize | SourceCapabilities.HotOffers);
        adapter.Capabilities.HasFlag(SourceCapabilities.PriceList).Should().BeFalse();
    }

    [Fact]
    public async Task PriceList_ThrowsNotSupported()
    {
        var adapter = CreateAdapter();
        await adapter.Invoking(a => a.GetPriceListAsync(
                new PriceListScope("MOW", "TR", AnchorDay.AddDays(14), AnchorDay.AddDays(21)), null, CancellationToken.None))
            .Should().ThrowAsync<NotSupportedException>();
    }
}

internal static class DemoAggregatorAdapterFactory
{
    public static readonly DateTimeOffset AnchorInstant = new(2026, 3, 10, 10, 0, 0, TimeSpan.Zero);

    public static FakeTimeProvider Clock(DateTimeOffset? instant = null)
        => new(instant ?? AnchorInstant);

    public static DemoAggregatorAdapter Create(
        TimeProvider? clock = null,
        int seed = DemoAggregatorOptions.DefaultSeed,
        int latencyMs = 0,
        double errorShare = 0)
        => new(
            new DemoAggregatorOptions
            {
                Seed = seed,
                ResponseLatencyMs = latencyMs,
                ErrorShare = errorShare
            },
            clock ?? Clock());
}

/// <summary>Часы, которые можно вернуть назад: FakeTimeProvider назад не ходит.</summary>
internal sealed class MutableClock : TimeProvider
{
    private DateTimeOffset _utcNow;

    public MutableClock(DateTimeOffset utcNow) => _utcNow = utcNow;

    public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;
}
