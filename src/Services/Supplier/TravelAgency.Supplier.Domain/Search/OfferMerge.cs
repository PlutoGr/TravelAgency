using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TravelAgency.Supplier.Domain.Search;

public static class OfferMerge
{
    public static string MergeKey(
        Guid hotelId,
        Guid operatorId,
        Guid departureCityId,
        DateOnly departureDate,
        int nights,
        string? roomTypeCode,
        string roomName,
        string mealCode,
        int adults,
        IReadOnlyList<int> childAges,
        bool flightIncluded)
        => Hash(string.Join('|',
            hotelId.ToString("N"),
            operatorId.ToString("N"),
            departureCityId.ToString("N"),
            departureDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            nights.ToString(CultureInfo.InvariantCulture),
            RoomKey(roomTypeCode, roomName),
            mealCode.Trim().ToUpperInvariant(),
            adults.ToString(CultureInfo.InvariantCulture),
            string.Join(',', childAges),
            flightIncluded ? "1" : "0"));

    public static string FoldKey(
        Guid hotelId,
        Guid departureCityId,
        DateOnly departureDate,
        int nights,
        string? roomTypeCode,
        string roomName,
        string mealCode,
        int adults,
        IReadOnlyList<int> childAges,
        bool flightIncluded)
        => Hash(string.Join('|',
            hotelId.ToString("N"),
            departureCityId.ToString("N"),
            departureDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            nights.ToString(CultureInfo.InvariantCulture),
            RoomKey(roomTypeCode, roomName),
            mealCode.Trim().ToUpperInvariant(),
            adults.ToString(CultureInfo.InvariantCulture),
            string.Join(',', childAges),
            flightIncluded ? "1" : "0"));

    public static string RoomKey(string? roomTypeCode, string roomName)
    {
        if (!string.IsNullOrWhiteSpace(roomTypeCode))
            return roomTypeCode.Trim().ToUpperInvariant();

        var chars = roomName.Trim().ToLowerInvariant()
            .Where(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c))
            .ToArray();
        return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static string QueryKey(string canonical) => Hash(canonical);

    private static string Hash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes);
    }
}
