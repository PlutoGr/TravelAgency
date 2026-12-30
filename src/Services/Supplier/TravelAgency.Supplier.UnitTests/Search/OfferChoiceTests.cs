using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Search;

namespace TravelAgency.Supplier.UnitTests.Search;

public sealed class OfferChoiceTests
{
    [Fact]
    public void FreshLowerPriority_WinsEvenIfMoreExpensive()
    {
        var now = new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero);
        var cheap = Offer(Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"), 50_000, now);
        var priority = Offer(Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"), 80_000, now);
        var winner = OfferChoice.Pick(
            [cheap, priority],
            new Dictionary<Guid, int> { [cheap.SourceId] = 50, [priority.SourceId] = 10 },
            now,
            TimeSpan.FromMinutes(10));
        winner.OfferId.Should().Be(priority.OfferId);
    }

    [Fact]
    public void StalePriority_YieldsToFreshOtherSource()
    {
        var now = new DateTimeOffset(2026, 3, 10, 10, 20, 0, TimeSpan.Zero);
        var stale = Offer(Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"), 50_000, now.AddMinutes(-15));
        var fresh = Offer(Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"), 80_000, now);
        var winner = OfferChoice.Pick(
            [stale, fresh],
            new Dictionary<Guid, int> { [stale.SourceId] = 10, [fresh.SourceId] = 50 },
            now,
            TimeSpan.FromMinutes(10));
        winner.OfferId.Should().Be(fresh.OfferId);
    }

    private static SearchOffer Offer(Guid sourceId, decimal price, DateTimeOffset received) => new()
    {
        OfferId = Guid.NewGuid(),
        SourceId = sourceId,
        PriceRub = price,
        ReceivedAt = received
    };
}
