namespace TravelAgency.Chat.Application.Access;

internal static class PageLimit
{
    public const int Default = 50;
    public const int Max = 100;

    public static int Clamp(int? limit)
    {
        if (limit is null or < 1)
            return Default;

        return Math.Min(limit.Value, Max);
    }
}
