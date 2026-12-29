namespace TravelAgency.Supplier.Domain.PriceFrom;

/// <summary>Правила ключа и срока слепка «цена от».</summary>
public static class PriceFromRules
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(6);

    public static int? NightsBucket(int nights) => nights switch
    {
        >= 6 and <= 8 => 1,
        >= 9 and <= 11 => 2,
        >= 12 and <= 14 => 3,
        _ => null
    };

    public static DateOnly WeekStart(DateOnly departure)
    {
        var offset = ((int)departure.DayOfWeek + 6) % 7;
        return departure.AddDays(-offset);
    }

    public static bool IsTwoAdultsWithoutChildren(int adults, IReadOnlyList<int>? childAges)
        => adults == 2 && (childAges is null || childAges.Count == 0);

    public static decimal? RublePrice(decimal price, string? currency, decimal? priceRub)
    {
        if (priceRub is { } rub)
            return rub;
        if (string.Equals(currency, "RUB", StringComparison.OrdinalIgnoreCase))
            return price;
        return null;
    }

    public static bool IsExpired(DateTimeOffset expiresAt, DateTimeOffset now)
        => expiresAt <= now;

    public static DateOnly TodayUtc(TimeProvider clock)
        => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public static DateOnly CurrentWeekStart(TimeProvider clock)
        => WeekStart(TodayUtc(clock));
}
