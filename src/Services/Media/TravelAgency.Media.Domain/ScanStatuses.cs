namespace TravelAgency.Media.Domain;

/// <summary>
/// Статус проверки вложения. Те же строки, что <c>MediaScanStatuses</c> в общем контракте.
/// </summary>
public static class ScanStatuses
{
    public const string Pending = "pending";
    public const string Clean = "clean";
    public const string Blocked = "blocked";
    public const string Unavailable = "unavailable";
}
