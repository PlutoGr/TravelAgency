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
    IReadOnlyList<string> Roles) : IRequest<MediaFileStream>;

/// <summary>Миниатюра ленты: только пересобранная копия проверенной картинки.</summary>
public sealed class GetChatAttachmentPreviewQueryHandler(
    IMediaFileRepository repository,
    IStorageService storage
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
            || !MediaReadPolicy.IsSafeImage(file.ContentType)
            || MediaReadPolicy.HasDangerousExtension(file.OriginalFileName))
            throw new MediaNotFoundException(request.Id);

        var preview = file.Thumbnails.FirstOrDefault(thumb =>
            string.Equals(thumb.SizeCode, MediaPurposes.ChatPreviewSize, StringComparison.Ordinal));
        if (preview is null)
            throw new MediaNotFoundException(request.Id);

        var stream = await storage.DownloadAsync(preview.StorageKey, ct);
        return new MediaFileStream(stream, file.ContentType);
    }
}
