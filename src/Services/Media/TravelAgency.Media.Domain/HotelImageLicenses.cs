namespace TravelAgency.Media.Domain;

/// <summary>Какие лицензии требуют указания авторства. Список свободных лицензий Media не ограничивает.</summary>
public static class HotelImageLicenses
{
    public static bool RequiresAttribution(string? license)
    {
        if (string.IsNullOrWhiteSpace(license))
            return false;

        var value = license.Trim();
        if (value.StartsWith("CC0", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("Public Domain", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "PD", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "собственная генерация", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return value.Contains("CC BY", StringComparison.OrdinalIgnoreCase)
            || value.Contains("CC-BY", StringComparison.OrdinalIgnoreCase);
    }
}
