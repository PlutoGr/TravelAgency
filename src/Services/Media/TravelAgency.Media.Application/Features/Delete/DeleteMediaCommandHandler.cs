using MediatR;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Domain.Exceptions;
using TravelAgency.Media.Domain.Interfaces;

namespace TravelAgency.Media.Application.Features.Delete;

public sealed class DeleteMediaCommandHandler(
    IMediaFileRepository repository,
    IStorageService storage,
    ICurrentUserService currentUser,
    IChatAttachmentLookup chat
) : IRequestHandler<DeleteMediaCommand>
{
    public async Task Handle(DeleteMediaCommand request, CancellationToken ct)
    {
        var file = await repository.GetByIdAsync(request.Id, ct)
            ?? throw new MediaNotFoundException(request.Id);

        if (file.Status == MediaFileStatus.Deleted)
            throw new MediaNotFoundException(request.Id);

        if (file.OwnerId != currentUser.UserId.ToString())
            throw new MediaAccessDeniedException(request.Id);

        if (MediaPurposes.IsChatAttachment(file.Purpose))
        {
            await EnsureChatDraftAsync(file, ct);
            if (!await repository.TryMarkChatDraftDeletedAsync(file.Id, ct))
                throw new MediaChatAttachmentSentException();
        }

        file.MarkAsDeleted();
        await storage.DeleteAsync(file.StorageKey, ct);

        foreach (var thumb in file.Thumbnails)
            await storage.DeleteAsync(thumb.StorageKey, ct);

        await repository.SaveChangesAsync(ct);
    }

    private async Task EnsureChatDraftAsync(Domain.Entities.MediaFile file, CancellationToken ct)
    {
        if (file.ChatAttached)
            throw new MediaChatAttachmentSentException();

        var referenced = await chat.ListReferencedAsync([file.Id], ct);
        if (referenced.Contains(file.Id))
            throw new MediaChatAttachmentSentException();
    }
}
