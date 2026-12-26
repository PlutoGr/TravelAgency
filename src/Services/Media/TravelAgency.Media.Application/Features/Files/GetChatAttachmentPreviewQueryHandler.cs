using MediatR;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Services;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Domain.Exceptions;
using TravelAgency.Media.Domain.Interfaces;

namespace TravelAgency.Media.Application.Features.Files;

public sealed record GetChatAttachmentPreviewQuery(
    Guid Id,
    Guid UserId,
    IReadOnlyList<string> Roles,
    string? Size = null,
    IReadOnlyList<string>? Rights = null) : IRequest<MediaFileStream>;

/// <summary>Миниатюра ленты: только пересобранная копия проверенной картинки.</summary>
public sealed class GetChatAttachmentPreviewQueryHandler(
    IMediaFileRepository repository,
    IStorageService storage,
    IChatAccessLookup chatAccess
) : IRequestHandler<GetChatAttachmentPreviewQuery, MediaFileStream>
{
    public async Task<MediaFileStream> Handle(GetChatAttachmentPreviewQuery request, CancellationToken ct)
    {
        var file = await repository.GetByIdAsync(request.Id, ct)
            ?? throw new MediaNotFoundException(request.Id);

        if (file.Status == MediaFileStatus.Deleted
            || !MediaPurposes.IsChatAttachment(file.Purpose)
            || !string.Equals(file.ScanStatus, ScanStatuses.Clean, StringComparison.Ordinal)
            || !MediaReadPolicy.CanRead(file, request.UserId, request.Roles)
            || (ChatAttachmentAccess.NeedsChatCheck(file, request.UserId, request.Roles, request.Rights)
                && file.ChatClientId is Guid previewClient
                && !await chatAccess.CanAccessAsync(
                    request.UserId,
                    request.Roles.FirstOrDefault() ?? string.Empty,
                    request.Rights ?? [],
                    previewClient,
                    ct))
            || !MediaReadPolicy.IsSafeImage(file.ContentType)
            || MediaReadPolicy.HasDangerousExtension(file.OriginalFileName))
            throw new MediaNotFoundException(request.Id);

        var sizeCode = ResolveSizeCode(request.Size);
        if (sizeCode is null)
            throw new MediaNotFoundException(request.Id);

        var preview = file.Thumbnails.FirstOrDefault(thumb =>
            string.Equals(thumb.SizeCode, sizeCode, StringComparison.Ordinal));
        if (preview is null
            && string.Equals(sizeCode, MediaPurposes.ChatPreviewLargeSize, StringComparison.Ordinal))
        {
            preview = file.Thumbnails.FirstOrDefault(thumb =>
                string.Equals(thumb.SizeCode, MediaPurposes.ChatPreviewSize, StringComparison.Ordinal));
        }

        if (preview is null)
            throw new MediaNotFoundException(request.Id);

        var stream = await storage.DownloadAsync(preview.StorageKey, ct);
        return new MediaFileStream(stream, file.ContentType);
    }

    private static string? ResolveSizeCode(string? size)
    {
        if (string.IsNullOrWhiteSpace(size)
            || string.Equals(size, MediaPurposes.ChatPreviewSize, StringComparison.Ordinal))
            return MediaPurposes.ChatPreviewSize;

        if (string.Equals(size, MediaPurposes.ChatPreviewLargeSize, StringComparison.Ordinal))
            return MediaPurposes.ChatPreviewLargeSize;

        return null;
    }
}
