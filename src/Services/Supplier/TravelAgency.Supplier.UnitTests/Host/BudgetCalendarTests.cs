using Microsoft.Extensions.Time.Testing;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Sources;

namespace TravelAgency.Supplier.UnitTests.Host;

public sealed class BudgetCalendarTests
{
    [Fact]
    public void DayBoundary_UsesSourceTimeZone_NotUtc()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 21, 30, 0, TimeSpan.Zero));
        BudgetCalendar.LocalDay(clock, "Europe/Moscow").Should().Be(new DateOnly(2026, 3, 11));
        BudgetCalendar.LocalDay(clock, "UTC").Should().Be(new DateOnly(2026, 3, 10));
    }

    [Fact]
    public void DefaultShares_AreSixtyTwentyFiveFifteen()
    {
        BudgetShares.Default.Visitors.Should().Be(60);
        BudgetShares.Default.Background.Should().Be(25);
        BudgetShares.Default.Actualization.Should().Be(15);
        BudgetShares.Default.LimitOf(BudgetShareNames.Background, 20).Should().Be(5);
    }
}
