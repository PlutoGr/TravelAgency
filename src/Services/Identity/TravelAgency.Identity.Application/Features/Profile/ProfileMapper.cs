using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;

namespace TravelAgency.Identity.Application.Features.Profile;

public static class ProfileMapper
{
    public const string AvatarPublicPathPrefix = "/api/v1/media/files/";
    public const string AvatarSizeCode = "a256";

    public static UserProfileDto ToDto(User user, IReadOnlyList<string>? rights = null) =>
        new(
            user.Id,
            user.Email,
            user.FirstName,
            user.LastName,
            user.Phone,
            user.Role.ToRoleString(),
            user.CreatedAt,
            BuildAvatarUrl(user.AvatarMediaFileId),
            rights ?? []);

    public static ManagerPublicCardDto ToPublicCard(User user, IReadOnlyList<ManagerTripPhoto> photos) =>
        new(
            user.Id,
            user.DisplayName,
            BuildAvatarUrl(user.AvatarMediaFileId),
            user.Position,
            user.TourismSince,
            user.About,
            ManagerCardText.ReadTags(user.TagsJson),
            photos.Select(ToPhoto).ToArray());

    public static ManagerTripPhotoDto ToPhoto(ManagerTripPhoto photo) =>
        new(
            photo.Id,
            BuildMediaUrl(photo.MediaFileId, "w800"),
            BuildMediaUrl(photo.MediaFileId, "w1600"));

    public static string? BuildAvatarUrl(Guid? mediaFileId) =>
        mediaFileId is null
            ? null
            : BuildMediaUrl(mediaFileId.Value, AvatarSizeCode);

    public static string BuildMediaUrl(Guid mediaFileId, string size) =>
        $"{AvatarPublicPathPrefix}{mediaFileId:D}/{size}";
}
