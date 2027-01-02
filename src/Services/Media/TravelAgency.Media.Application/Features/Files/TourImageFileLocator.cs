using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Domain.Exceptions;
using TravelAgency.Media.Domain.Interfaces;

namespace TravelAgency.Media.Application.Features.Files;

internal static class TourImageFileLocator
{
    public static async Task<MediaFile> RequireActiveTourImage(
        IMediaFileRepository repository,
        Guid id,
        CancellationToken ct)
    {
        var file = await repository.GetByIdAsync(id, ct);
        if (file is null
            || file.Status == MediaFileStatus.Deleted
            || !MediaPurposes.IsTourImage(file.Purpose))
        {
            throw new MediaNotFoundException(id);
        }

        return file;
    }

    public static async Task<MediaFile> RequireActivePublicImage(
        IMediaFileRepository repository,
        Guid id,
        CancellationToken ct)
    {
        var file = await repository.GetByIdAsync(id, ct);
        if (file is null
            || file.Status == MediaFileStatus.Deleted
            || !(MediaPurposes.IsTourImage(file.Purpose)
                || MediaPurposes.IsAvatar(file.Purpose)
                || MediaPurposes.IsTripPhoto(file.Purpose)
                || MediaPurposes.IsHotelImage(file.Purpose)))
        {
            throw new MediaNotFoundException(id);
        }

        return file;
    }

    public static MediaFileThumbnail RequirePreview(MediaFile file, string size)
    {
        if (MediaPurposes.IsAvatar(file.Purpose))
        {
            if (!AvatarSizes.IsKnown(size))
                throw new MediaNotFoundException(file.Id);
        }
        else if (MediaPurposes.IsHotelImage(file.Purpose))
        {
            if (!HotelImageSizes.IsKnown(size))
                throw new MediaNotFoundException(file.Id);
        }
        else if (!TourImageSizes.IsKnown(size))
        {
            throw new MediaNotFoundException(file.Id);
        }

        var thumb = file.Thumbnails.FirstOrDefault(t =>
            string.Equals(t.SizeCode, size, StringComparison.Ordinal));
        if (thumb is null)
            throw new MediaNotFoundException(file.Id);

        return thumb;
    }
}
