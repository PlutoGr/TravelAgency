using System.Globalization;
using System.Text;

namespace TravelAgency.Media.Application.Services;

/// <summary>
/// Content-Disposition: attachment с безопасным именем.
/// Управляющие символы и путь отбрасываются, кириллица уходит в filename*.
/// </summary>
public static class AttachmentContentDisposition
{
    public const string OctetStream = "application/octet-stream";

    public static string Build(string? originalFileName)
    {
        var safe = SafeName(originalFileName);
        var ascii = AsciiFallback(safe);
        var encoded = Uri.EscapeDataString(safe);
        return $"attachment; filename=\"{ascii}\"; filename*=UTF-8''{encoded}";
    }

    public static string SafeName(string? originalFileName)
    {
        if (string.IsNullOrWhiteSpace(originalFileName))
            return "file";

        var name = originalFileName.Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        if (slash >= 0)
            name = name[(slash + 1)..];

        var cleaned = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            if (char.IsControl(c)
                || char.GetUnicodeCategory(c) == UnicodeCategory.Format
                || c is '"' or ';' or '/' or '\\')
                continue;
            cleaned.Append(c);
        }

        var result = cleaned.ToString().Trim().Trim('.');
        if (result.Length == 0)
            return "file";

        return result.Length > 255 ? result[..255] : result;
    }

    private static string AsciiFallback(string safeName)
    {
        var ascii = new StringBuilder(safeName.Length);
        foreach (var c in safeName)
            ascii.Append(c <= 127 ? c : '_');

        var fallback = ascii.ToString();
        var stem = fallback.Replace("_", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal);
        if (stem.Length == 0)
            return "file";

        return fallback;
    }
}
