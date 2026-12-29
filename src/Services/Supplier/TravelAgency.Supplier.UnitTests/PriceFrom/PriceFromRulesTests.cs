using TravelAgency.Supplier.Domain.PriceFrom;

namespace TravelAgency.Supplier.UnitTests.PriceFrom;

public sealed class PriceFromRulesTests
{
    [Fact]
    public void Tk4_OnlyTwoAdultsWithoutChildren_AndNightsBuckets_AndMondayWeek()
    {
        PriceFromRules.IsTwoAdultsWithoutChildren(2, []).Should().BeTrue();
        PriceFromRules.IsTwoAdultsWithoutChildren(2, null).Should().BeTrue();
        PriceFromRules.IsTwoAdultsWithoutChildren(1, []).Should().BeFalse();
        PriceFromRules.IsTwoAdultsWithoutChildren(3, []).Should().BeFalse();
        PriceFromRules.IsTwoAdultsWithoutChildren(2, [5]).Should().BeFalse();

        PriceFromRules.NightsBucket(1).Should().BeNull();
        PriceFromRules.NightsBucket(5).Should().BeNull();
        PriceFromRules.NightsBucket(6).Should().Be(1);
        PriceFromRules.NightsBucket(8).Should().Be(1);
        PriceFromRules.NightsBucket(9).Should().Be(2);
        PriceFromRules.NightsBucket(11).Should().Be(2);
        PriceFromRules.NightsBucket(12).Should().Be(3);
        PriceFromRules.NightsBucket(14).Should().Be(3);
        PriceFromRules.NightsBucket(15).Should().BeNull();
        PriceFromRules.NightsBucket(30).Should().BeNull();

        var monday = new DateOnly(2026, 3, 9);
        PriceFromRules.WeekStart(monday).Should().Be(monday);
        PriceFromRules.WeekStart(monday.AddDays(1)).Should().Be(monday);
        PriceFromRules.WeekStart(monday.AddDays(6)).Should().Be(monday);
        PriceFromRules.WeekStart(monday.AddDays(7)).Should().Be(monday.AddDays(7));
        monday.DayOfWeek.Should().Be(DayOfWeek.Monday);
    }

    [Fact]
    public void SnapshotAtExpiryInstant_IsExpired()
    {
        var received = new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero);
        var expires = received.Add(PriceFromRules.Lifetime);
        PriceFromRules.IsExpired(expires, expires.AddTicks(-1)).Should().BeFalse();
        PriceFromRules.IsExpired(expires, expires).Should().BeTrue();
    }

    [Fact]
    public void RublePrice_UsesPriceRubOrRubCurrency()
    {
        PriceFromRules.RublePrice(100, "EUR", 9500).Should().Be(9500);
        PriceFromRules.RublePrice(8000, "RUB", null).Should().Be(8000);
        PriceFromRules.RublePrice(100, "EUR", null).Should().BeNull();
    }
}
