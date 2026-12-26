namespace TravelAgency.Supplier.Application.Hosting;

public static class SourceScheduleClock
{
    public static DateTimeOffset NextRun(int? intervalMinutes, TimeOnly? dailyAt, string timeZoneId, DateTimeOffset now)
    {
        if (dailyAt is { } at)
        {
            var zone = BudgetCalendar.Resolve(timeZoneId);
            var local = TimeZoneInfo.ConvertTime(now, zone);
            var nextLocal = local.Date.Add(at.ToTimeSpan());
            if (nextLocal <= local.DateTime)
                nextLocal = nextLocal.AddDays(1);
            return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(nextLocal, DateTimeKind.Unspecified), zone);
        }

        var minutes = intervalMinutes is > 0 ? intervalMinutes.Value : 60;
        return now.AddMinutes(minutes);
    }
}
