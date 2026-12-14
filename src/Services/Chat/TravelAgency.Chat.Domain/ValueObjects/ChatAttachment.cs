using System.Text.Json.Serialization;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Exceptions;

namespace TravelAgency.Chat.Domain.ValueObjects;

/// <summary>
/// Снимок вложения: { mediaId, fileName, sizeBytes, contentType, kind }.
/// Статус проверки хранит Media.
/// </summary>
public sealed class ChatAttachment
{
    public const int MaxFileNameLength = 255;
    public const int MaxContentTypeLength = 200;

    public Guid MediaId { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string ContentType { get; private set; } = string.Empty;
    public AttachmentKind Kind { get; private set; }

    private ChatAttachment() { }

    [JsonConstructor]
    public ChatAttachment(Guid mediaId, string fileName, long sizeBytes, string contentType, AttachmentKind kind)
    {
        MediaId = mediaId;
        FileName = fileName;
        SizeBytes = sizeBytes;
        ContentType = contentType;
        Kind = kind;
    }

    public static ChatAttachment Create(
        Guid mediaId,
        string fileName,
        long sizeBytes,
        string contentType,
        AttachmentKind kind)
    {
        if (mediaId == Guid.Empty)
            throw new ChatDomainException("MediaId must not be empty.");

        if (string.IsNullOrWhiteSpace(fileName))
            throw new ChatDomainException("FileName must not be null or empty.");

        if (fileName.Trim().Length > MaxFileNameLength)
            throw new ChatDomainException($"FileName must not exceed {MaxFileNameLength} characters.");

        if (sizeBytes < 0)
            throw new ChatDomainException("SizeBytes must not be negative.");

        if (contentType is null)
            throw new ChatDomainException("ContentType must not be null.");

        if (contentType.Trim().Length > MaxContentTypeLength)
            throw new ChatDomainException($"ContentType must not exceed {MaxContentTypeLength} characters.");

        if (!Enum.IsDefined(kind))
            throw new ChatDomainException($"Invalid attachment kind: {kind}.");

        return new ChatAttachment(mediaId, fileName.Trim(), sizeBytes, contentType.Trim(), kind);
    }

    /// <summary>
    /// Старый путь передаёт только идентификатор медиа. Остальные поля снимка заполняет позже отправка файлов.
    /// </summary>
    public static ChatAttachment FromLegacyMediaId(Guid mediaId)
    {
        if (mediaId == Guid.Empty)
            throw new ChatDomainException("MediaId must not be empty.");

        return new ChatAttachment(mediaId, string.Empty, 0, string.Empty, AttachmentKind.File);
    }

    public static IReadOnlyList<ChatAttachment>? FromLegacyMediaIds(IReadOnlyList<string>? ids)
    {
        if (ids is not { Count: > 0 })
            return null;

        var list = new List<ChatAttachment>(ids.Count);
        foreach (var id in ids)
        {
            if (!Guid.TryParse(id, out var mediaId))
                throw new ChatDomainException("Attachment must be a media id.");

            list.Add(FromLegacyMediaId(mediaId));
        }

        return list;
    }
}
