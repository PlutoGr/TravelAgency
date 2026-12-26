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

    [Fact]
    public void DailyNextRun_SkipsSpringForwardGap()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var now = new DateTimeOffset(2026, 3, 8, 5, 0, 0, TimeSpan.Zero);
        var next = SourceScheduleClock.NextRun(null, new TimeOnly(2, 30), "America/New_York", now);
        next.Should().BeAfter(now);
        var local = TimeZoneInfo.ConvertTime(next, zone);
        zone.IsInvalidTime(DateTime.SpecifyKind(local.DateTime, DateTimeKind.Unspecified)).Should().BeFalse();
        local.Date.Should().Be(new DateTime(2026, 3, 8));
    }
}
