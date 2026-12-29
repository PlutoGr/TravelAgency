using System.Text.RegularExpressions;

namespace TravelAgency.Supplier.Domain.Matching;

public static class HotelNameNormalizer
{
    private static readonly HashSet<string> DropWords = new(StringComparer.Ordinal)
    {
        "hotel", "resort", "spa", "hotels"
    };

    private static readonly Regex Stars = new(@"\b\d\s*\*+", RegexOptions.Compiled);
    private static readonly Regex NonWord = new(@"[^\p{L}\p{Nd}]+", RegexOptions.Compiled);

    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var value = name.Trim().ToLowerInvariant();
        value = Stars.Replace(value, " ");
        value = NonWord.Replace(value, " ");
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(part => !DropWords.Contains(part) && part is not "star" and not "stars" and not "звезд" and not "звёзд" and not "звезды")
            .ToArray();
        return string.Join(' ', parts);
    }
}

public static class TrigramSimilarity
{
    public static double Score(string? left, string? right)
    {
        var a = Trigrams(left);
        var b = Trigrams(right);
        if (a.Count == 0 || b.Count == 0)
            return 0;

        var intersection = 0;
        foreach (var gram in a)
        {
            if (b.Contains(gram))
                intersection++;
        }

        return intersection / (double)(a.Count + b.Count - intersection);
    }

    private static HashSet<string> Trigrams(string? value)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(value))
            return set;

        var padded = "  " + value.Trim().ToLowerInvariant() + " ";
        for (var i = 0; i <= padded.Length - 3; i++)
            set.Add(padded.Substring(i, 3));
        return set;
    }
}

public static class GeoDistance
{
    public static double Meters(double lat1, double lon1, double lat2, double lon2)
    {
        const double radius = 6_371_000;
        var dLat = ToRad(lat2 - lat1);
        var dLon = ToRad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2))
                * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * radius * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private static double ToRad(double degrees) => degrees * Math.PI / 180.0;
}

public sealed record HotelMatchInput(
    string Name,
    string NormalizedName,
    Guid CountryId,
    Guid ResortId,
    int? Stars,
    double? Latitude,
    double? Longitude);

public static class HotelMatchScorer
{
    public const double ResortWeight = 0.2;
    public const double NameWeight = 0.5;
    public const double StarsWeight = 0.1;
    public const double CoordinatesWeight = 0.2;
    public const double CoordinateMeters = 300;

    public static double Score(HotelMatchInput source, HotelMatchInput candidate)
    {
        if (source.CountryId != candidate.CountryId)
            return 0;

        var score = 0d;
        if (source.ResortId == candidate.ResortId)
            score += ResortWeight;

        score += NameWeight * TrigramSimilarity.Score(source.NormalizedName, candidate.NormalizedName);

        if (source.Stars is { } stars && candidate.Stars is { } otherStars && stars == otherStars)
            score += StarsWeight;

        if (source.Latitude is { } lat1 && source.Longitude is { } lon1
            && candidate.Latitude is { } lat2 && candidate.Longitude is { } lon2
            && GeoDistance.Meters(lat1, lon1, lat2, lon2) < CoordinateMeters)
            score += CoordinatesWeight;

        return score;
    }
}

public enum HotelMatchKind
{
    Auto,
    Pending,
    New
}

public sealed record HotelMatchDecisionResult(HotelMatchKind Kind, Guid? CandidateHotelId, double Score);

public static class HotelMatchDecision
{
    public static HotelMatchDecisionResult Decide(
        IReadOnlyList<(Guid HotelId, double Score)> candidates,
        double autoThreshold,
        double pendingThreshold)
    {
        if (candidates.Count == 0)
            return new HotelMatchDecisionResult(HotelMatchKind.New, null, 0);

        var ordered = candidates.OrderByDescending(c => c.Score).ToList();
        var best = ordered[0];
        var confident = ordered.Where(c => c.Score >= autoThreshold).ToList();
        if (confident.Count == 1)
            return new HotelMatchDecisionResult(HotelMatchKind.Auto, confident[0].HotelId, confident[0].Score);
        if (confident.Count > 1 || best.Score >= pendingThreshold)
            return new HotelMatchDecisionResult(HotelMatchKind.Pending, best.HotelId, best.Score);
        return new HotelMatchDecisionResult(HotelMatchKind.New, best.HotelId, best.Score);
    }
}
