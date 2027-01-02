namespace TravelAgency.Media.Domain;

/// <summary>Публичные размеры фото отеля: исходный кадр и превью как у фото тура.</summary>
public static class HotelImageSizes
{
    public const string Original = "original";

    public static bool IsKnown(string? size) =>
        string.Equals(size, Original, StringComparison.Ordinal)
        || TourImageSizes.IsKnown(size);
}
