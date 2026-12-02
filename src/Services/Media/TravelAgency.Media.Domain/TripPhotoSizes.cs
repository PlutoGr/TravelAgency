namespace TravelAgency.Media.Domain;

/// <summary>Limits for a manager trip photo. Previews reuse <see cref="TourImageSizes"/>.</summary>
public static class TripPhotoSizes
{
    public const long MaxFileSizeBytes = 5 * 1024 * 1024;
}
