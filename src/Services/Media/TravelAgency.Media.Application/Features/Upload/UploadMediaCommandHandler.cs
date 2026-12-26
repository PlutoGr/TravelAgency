using System.Security.Cryptography;
using MediatR;
using Microsoft.Extensions.Options;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Services;
using TravelAgency.Media.Application.Settings;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Exceptions;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Media.Application.Features.Upload;

public sealed class UploadMediaCommandHandler(
    IStorageService storage,
    IImageProcessingService imageProcessor,
    IMediaFileRepository repository,
    ICurrentUserService currentUser,
    IOptions<UploadSettings> uploadOptions,
    TimeProvider time,
    IUserAccountLookup accounts,
    IChatAccessLookup chatAccess
) : IRequestHandler<UploadMediaCommand, UploadMediaResponse>
{
    public async Task<UploadMediaResponse> Handle(UploadMediaCommand request, CancellationToken ct)
    {
        if (MediaPurposes.IsChatAttachment(request.Purpose))
            return await UploadChatAttachmentAsync(request, ct);

        var isTourImage = MediaPurposes.IsTourImage(request.Purpose);
        var isAvatar = MediaPurposes.IsAvatar(request.Purpose);
        var isTripPhoto = MediaPurposes.IsTripPhoto(request.Purpose);
        if (isTourImage)
            EnsureManagerOrAdmin();
        if (isTripPhoto)
            EnsureManagerOrAdmin("Загружать фото из поездок может менеджер или администратор.");
        if (isAvatar)
            EnsureAuthenticated();

        var fileId = Guid.NewGuid();
        var sanitizedFileName = FileNameSanitizer.Sanitize(request.FileName);
        var storageKey = $"{currentUser.UserId:N}/{fileId}/{sanitizedFileName}";

        if (isAvatar)
            return await UploadAvatarAsync(request, fileId, storageKey, ct);
        if (isTripPhoto)
            return await UploadTripPhotoAsync(request, fileId, storageKey, ct);

        int? width = null;
        int? height = null;
        var isImage = imageProcessor.IsImage(request.ContentType);
        if (isTourImage || isImage)
        {
            var dimensions = await ReadDimensionsAsync(request.FileContent, ct);
            width = dimensions.Width;
            height = dimensions.Height;
        }

        if (request.FileContent.CanSeek)
            request.FileContent.Position = 0;

        await storage.UploadAsync(request.FileContent, storageKey, request.ContentType, ct);

        var mediaFile = MediaFile.Create(
            request.FileName,
            request.ContentType,
            request.SizeBytes,
            storageKey,
            currentUser.UserId.ToString(),
            isTourImage ? MediaPurposes.TourImage : MediaPurposes.General,
            width,
            height,
            fileId);

        if (isTourImage)
            await AddSizedPreviewsAsync(request.FileContent, storageKey, mediaFile, ct);
        else if (isImage)
            await AddLegacyThumbnailsAsync(request, storageKey, mediaFile, width!.Value, ct);

        await repository.AddAsync(mediaFile, ct);
        await repository.SaveChangesAsync(ct);

        return ToResponse(mediaFile, isTourImage ? false : null);
    }

    private async Task<UploadMediaResponse> UploadChatAttachmentAsync(UploadMediaCommand request, CancellationToken ct)
    {
        EnsureAuthenticated();
        var chatClientId = await ResolveChatClientAsync(request.ChatClientId, ct);
        if (ChatAttachmentAccess.NeedsUploadCheck(currentUser.Role, currentUser.Rights)
            && !await chatAccess.CanAccessAsync(
                currentUser.UserId,
                currentUser.Role,
                currentUser.Rights ?? [],
                chatClientId,
                ct))
            throw new MediaAccessDeniedException("Нет доступа к этому чату.");

        var now = time.GetUtcNow();
        var limit = uploadOptions.Value.ChatAttachmentUploadsPerHour;
        var fileId = Guid.NewGuid();
        var sanitizedFileName = FileNameSanitizer.Sanitize(request.FileName);
        var storageKey = $"quarantine/{currentUser.UserId:N}/{fileId}/{sanitizedFileName}";
        var (contentType, width, height) = await ClassifyChatFileAsync(request, ct);

        var mediaFile = MediaFile.Create(
            request.FileName,
            contentType,
            request.SizeBytes,
            storageKey,
            currentUser.UserId.ToString(),
            MediaPurposes.ChatAttachment,
            width,
            height,
            fileId,
            now,
            chatClientId,
            ScanStatuses.Pending,
            request.ChatAsFile);
        mediaFile.HoldScan(now);

        var reserved = await repository.TryReserveChatUploadAsync(
            mediaFile,
            limit,
            now.AddHours(-1),
            ct);
        if (!reserved)
            throw new UploadRateLimitException("Chat attachment upload limit exceeded.");

        try
        {
            if (request.FileContent.CanSeek)
                request.FileContent.Position = 0;

            await storage.UploadAsync(request.FileContent, storageKey, contentType, ct);
        }
        catch
        {
            await repository.RemoveAsync(mediaFile.Id, CancellationToken.None);
            throw;
        }

        try
        {
            await repository.ReleaseScanAsync(mediaFile.Id, CancellationToken.None);
        }
        catch (Exception)
        {
            // Строка и байты уже сохранены. Проверка начнётся после паузы удержания.
        }

        return ToResponse(mediaFile, false);
    }

    private async Task<Guid> ResolveChatClientAsync(Guid? requestedClientId, CancellationToken ct)
    {
        var role = currentUser.Role;
        var isClient = string.Equals(role, AppRoles.Client, StringComparison.Ordinal);
        var isStaff = string.Equals(role, AppRoles.Manager, StringComparison.Ordinal)
            || string.Equals(role, AppRoles.Admin, StringComparison.Ordinal);

        if (isClient)
        {
            if (requestedClientId is null || requestedClientId == Guid.Empty || requestedClientId == currentUser.UserId)
                return currentUser.UserId;

            throw new MediaAccessDeniedException("A client can upload a chat attachment only for themselves.");
        }

        if (!isStaff)
            throw new MediaAccessDeniedException("Chat attachment upload is not allowed.");

        if (requestedClientId is null || requestedClientId == Guid.Empty)
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["clientId"] = ["Chat client is required."]
            });
        }

        UserAccount? account;
        try
        {
            account = await accounts.FindAsync(requestedClientId.Value, ct);
        }
        catch (UserDirectoryUnavailableException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new UserDirectoryUnavailableException("Identity is unavailable.");
        }

        if (account is null || !string.Equals(account.Role, AppRoles.Client, StringComparison.Ordinal))
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["clientId"] = ["Chat client was not found."]
            });
        }

        return account.Id;
    }

    private async Task<(string ContentType, int? Width, int? Height)> ClassifyChatFileAsync(
        UploadMediaCommand request,
        CancellationToken ct)
    {
        var declared = string.IsNullOrWhiteSpace(request.ContentType)
            ? AttachmentContentDisposition.OctetStream
            : request.ContentType;

        var sniffed = await FileContentValidator.DetectSafeImageContentTypeAsync(request.FileContent, ct);
        if (sniffed is null)
            return (declared, null, null);

        try
        {
            var dimensions = await imageProcessor.GetDimensionsAsync(request.FileContent, ct);
            if (dimensions.Width <= 0 || dimensions.Height <= 0)
                return (declared, null, null);

            return (sniffed, dimensions.Width, dimensions.Height);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return (declared, null, null);
        }
    }

    private async Task<UploadMediaResponse> UploadAvatarAsync(
        UploadMediaCommand request,
        Guid fileId,
        string storageKey,
        CancellationToken ct)
    {
        // Validate the bytes are a real image before mutating.
        _ = await ReadDimensionsAsync(request.FileContent, ct);
        if (request.FileContent.CanSeek)
            request.FileContent.Position = 0;

        var avatar = await imageProcessor.CreateSquareAvatarAsync(
            request.FileContent,
            AvatarSizes.SidePixels,
            ct);
        await using (avatar.Content)
        {
            var avatarKey = $"{storageKey}-avatar-{AvatarSizes.A256}";
            await storage.UploadAsync(avatar.Content, avatarKey, avatar.ContentType, ct);

            // Separate preview object so delete can remove both keys safely.
            if (avatar.Content.CanSeek)
                avatar.Content.Position = 0;
            var previewKey = $"{avatarKey}-preview-{AvatarSizes.A256}";
            await storage.UploadAsync(avatar.Content, previewKey, avatar.ContentType, ct);

            var mediaFile = MediaFile.Create(
                request.FileName,
                avatar.ContentType,
                avatar.Content.CanSeek ? avatar.Content.Length : request.SizeBytes,
                avatarKey,
                currentUser.UserId.ToString(),
                MediaPurposes.Avatar,
                avatar.Width,
                avatar.Height,
                fileId);
            mediaFile.AddThumbnail(previewKey, avatar.Width, avatar.Height, AvatarSizes.A256);
            mediaFile.MarkPublic();

            await repository.AddAsync(mediaFile, ct);
            await repository.SaveChangesAsync(ct);

            return ToResponse(mediaFile, true);
        }
    }

    private async Task<UploadMediaResponse> UploadTripPhotoAsync(
        UploadMediaCommand request,
        Guid fileId,
        string storageKey,
        CancellationToken ct)
    {
        _ = await ReadDimensionsAsync(request.FileContent, ct);
        if (request.FileContent.CanSeek)
            request.FileContent.Position = 0;

        var clean = await imageProcessor.CopyWithoutMetadataAsync(request.FileContent, ct);
        await using (clean.Content)
        {
            await storage.UploadAsync(clean.Content, storageKey, clean.ContentType, ct);
            if (clean.Content.CanSeek)
                clean.Content.Position = 0;

            var mediaFile = MediaFile.Create(
                request.FileName,
                clean.ContentType,
                clean.Content.CanSeek ? clean.Content.Length : request.SizeBytes,
                storageKey,
                currentUser.UserId.ToString(),
                MediaPurposes.TripPhoto,
                clean.Width,
                clean.Height,
                fileId);
            mediaFile.MarkPublic();
            await AddSizedPreviewsAsync(clean.Content, storageKey, mediaFile, ct);

            await repository.AddAsync(mediaFile, ct);
            await repository.SaveChangesAsync(ct);
            return ToResponse(mediaFile, true);
        }
    }

    private void EnsureAuthenticated()
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId == Guid.Empty)
            throw new UnauthorizedAccessException("Authentication is required.");
    }

    private void EnsureManagerOrAdmin(string message = "Tour image upload requires a manager or admin.")
    {
        EnsureAuthenticated();

        var role = currentUser.Role;
        if (!string.Equals(role, AppRoles.Manager, StringComparison.Ordinal)
            && !string.Equals(role, AppRoles.Admin, StringComparison.Ordinal))
        {
            throw new MediaAccessDeniedException(message);
        }
    }

    private async Task<ImageDimensions> ReadDimensionsAsync(Stream content, CancellationToken ct)
    {
        try
        {
            var dimensions = await imageProcessor.GetDimensionsAsync(content, ct);
            if (dimensions.Width <= 0 || dimensions.Height <= 0)
                throw new InvalidOperationException("Image dimensions are empty.");
            return dimensions;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["FileContent"] = ["File is not a valid image."]
            });
        }
    }

    private async Task AddSizedPreviewsAsync(
        Stream content,
        string storageKey,
        MediaFile mediaFile,
        CancellationToken ct)
    {
        foreach (var (code, maxWidth) in TourImageSizes.All)
        {
            if (content.CanSeek)
                content.Position = 0;

            var resized = await imageProcessor.ResizeWithinAsync(content, maxWidth, ct);
            await using (resized.Content)
            {
                var previewKey = $"{storageKey}-preview-{code}";
                await storage.UploadAsync(resized.Content, previewKey, resized.ContentType, ct);
                mediaFile.AddThumbnail(previewKey, resized.Width, resized.Height, code);
            }
        }
    }

    private async Task AddLegacyThumbnailsAsync(
        UploadMediaCommand request,
        string storageKey,
        MediaFile mediaFile,
        int originalWidth,
        CancellationToken ct)
    {
        foreach (var thumbWidth in ThumbnailWidthList.DistinctPositive(uploadOptions.Value.ThumbnailWidths))
        {
            if (originalWidth <= thumbWidth)
                continue;

            if (request.FileContent.CanSeek)
                request.FileContent.Position = 0;

            var resized = await imageProcessor.ResizeWithinAsync(request.FileContent, thumbWidth, ct);
            await using (resized.Content)
            {
                if (resized.Width <= 0 || resized.Height <= 0 || resized.Width > originalWidth)
                    continue;

                var thumbKey = $"{storageKey}-thumb-{thumbWidth}";
                await storage.UploadAsync(resized.Content, thumbKey, resized.ContentType, ct);
                mediaFile.AddThumbnail(thumbKey, resized.Width, resized.Height);
            }
        }
    }

    private static UploadMediaResponse ToResponse(MediaFile mediaFile, bool? isPublic)
    {
        var thumbnailResponses = new List<ThumbnailResponse>(mediaFile.Thumbnails.Count);
        foreach (var thumb in mediaFile.Thumbnails)
        {
            thumbnailResponses.Add(new ThumbnailResponse(
                CreateDeterministicGuid(thumb.StorageKey),
                thumb.Width,
                thumb.Height));
        }

        return new UploadMediaResponse(
            mediaFile.Id,
            mediaFile.OriginalFileName,
            mediaFile.ContentType,
            mediaFile.SizeBytes,
            thumbnailResponses,
            mediaFile.UploadedAt,
            mediaFile.Width,
            mediaFile.Height,
            isPublic);
    }

    private static Guid CreateDeterministicGuid(string value)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(value);
        var hash = SHA256.HashData(bytes);
        return new Guid(hash.AsSpan(0, 16));
    }
}
