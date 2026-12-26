using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.ValueObjects;
using TravelAgency.Shared.Contracts.Media;

namespace TravelAgency.Chat.Application.Conversations;

internal static class ConversationAttachments
{
    public const string Purpose = "chat-attachment";
    public const int MaxCount = 100;

    public static async Task<(IReadOnlyList<ChatAttachment>? Attachments, IReadOnlyDictionary<Guid, string?> Scans)> RequireForSendAsync(
        IMediaGrpcClient media,
        IReadOnlyList<Guid>? attachmentIds,
        Guid senderId,
        Guid chatClientId,
        CancellationToken ct)
    {
        if (attachmentIds is null || attachmentIds.Count == 0)
            return (null, new Dictionary<Guid, string?>());

        if (attachmentIds.Count > MaxCount || attachmentIds.Distinct().Count() != attachmentIds.Count)
            throw new BadRequestException("Список вложений неверный.");

        var files = await media.GetFilesAsync(attachmentIds, ct);
        var byId = files.ToDictionary(file => file.Id);
        var attachments = new List<ChatAttachment>(attachmentIds.Count);
        var scans = new Dictionary<Guid, string?>(attachmentIds.Count);
        foreach (var id in attachmentIds)
        {
            if (!byId.TryGetValue(id, out var file) || !CanAttach(file, senderId, chatClientId))
                throw new BadRequestException("Вложение нельзя отправить.");

            var kind = IsImage(file.ContentType) && !file.ChatAsFile ? AttachmentKind.Image : AttachmentKind.File;
            attachments.Add(ChatAttachment.Create(
                file.Id,
                file.FileName,
                file.SizeBytes,
                file.ContentType,
                kind));
            scans[file.Id] = string.IsNullOrEmpty(file.ScanStatus) ? null : file.ScanStatus;
        }

        return (attachments, scans);
    }

    public static async Task<IReadOnlyDictionary<Guid, string?>?> ReadScanStatusesAsync(
        IMediaGrpcClient media,
        IEnumerable<Guid> mediaIds,
        CancellationToken ct)
    {
        var ids = mediaIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<Guid, string?>();

        try
        {
            var scans = new Dictionary<Guid, string?>(ids.Length);
            foreach (var chunk in ids.Chunk(MaxCount))
            {
                var files = await media.GetFilesAsync(chunk, ct);
                var found = new HashSet<Guid>();
                foreach (var file in files)
                {
                    found.Add(file.Id);
                    scans[file.Id] = string.IsNullOrEmpty(file.ScanStatus) ? null : file.ScanStatus;
                }

                foreach (var id in chunk)
                {
                    if (!found.Contains(id))
                        scans[id] = MediaScanStatuses.Unavailable;
                }
            }

            return scans;
        }
        catch (ServiceUnavailableException)
        {
            return null;
        }
    }

    private static bool CanAttach(MediaFileRecord file, Guid senderId, Guid chatClientId)
    {
        if (!string.Equals(file.Purpose, Purpose, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!Guid.TryParse(file.OwnerId, out var owner) || owner != senderId)
            return false;

        if (file.ChatClientId != chatClientId)
            return false;

        if (MediaScanStatuses.IsBlocked(file.ScanStatus))
            return false;

        return MediaScanStatuses.IsPending(file.ScanStatus) || MediaScanStatuses.IsClean(file.ScanStatus);
    }

    private static bool IsImage(string? contentType) =>
        contentType is "image/jpeg" or "image/png" or "image/webp" or "image/gif";
}
