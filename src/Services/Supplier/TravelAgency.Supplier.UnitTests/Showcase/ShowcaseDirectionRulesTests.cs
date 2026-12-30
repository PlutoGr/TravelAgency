using Microsoft.Extensions.Time.Testing;
using TravelAgency.Supplier.Domain.Showcase;

namespace TravelAgency.Supplier.UnitTests.Showcase;

public sealed class ShowcaseDirectionRulesTests
{
    [Fact]
    public void MissingDates_UseTodayThroughTodayPlusFourteen()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var range = ShowcaseDirectionRules.ResolveDepartureRange(null, null, today);
        range.From.Should().Be(today);
        range.To.Should().Be(today.AddDays(14));
    }

    [Fact]
    public void OnlyStart_AddsFourteenDays_OnlyEnd_StartsToday()
    {
        var today = new DateOnly(2026, 3, 10);
        ShowcaseDirectionRules.ResolveDepartureRange(today.AddDays(2), null, today)
            .Should().Be((today.AddDays(2), today.AddDays(16)));
        ShowcaseDirectionRules.ResolveDepartureRange(null, today.AddDays(5), today)
            .Should().Be((today, today.AddDays(5)));
    }

    [Fact]
    public void ValidUntilDay_IsStillValid()
    {
        var today = new DateOnly(2026, 3, 10);
        ShowcaseDirectionRules.IsExpired(today, today).Should().BeFalse();
        ShowcaseDirectionRules.IsExpired(today.AddDays(-1), today).Should().BeTrue();
    }
}
