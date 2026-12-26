namespace TravelAgency.Supplier.Application.Hosting;

public static class BudgetCalendar
{
    public static TimeZoneInfo Resolve(string timeZoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZoneId, out var windowsId))
                return TimeZoneInfo.FindSystemTimeZoneById(windowsId);
            throw;
        }
        catch (InvalidTimeZoneException)
        {
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZoneId, out var windowsId))
                return TimeZoneInfo.FindSystemTimeZoneById(windowsId);
            throw;
        }
    }

    public static DateTimeOffset LocalNow(TimeProvider clock, string timeZoneId)
    {
        var zone = Resolve(timeZoneId);
        return TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone);
    }

    public static DateOnly LocalDay(TimeProvider clock, string timeZoneId)
        => DateOnly.FromDateTime(LocalNow(clock, timeZoneId).DateTime);

    public static bool IsAfterReleaseHour(TimeProvider clock, string timeZoneId, int hour)
        => LocalNow(clock, timeZoneId).Hour >= hour;
}
