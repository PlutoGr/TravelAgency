using System.Text.Json;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.ValueObjects;
using TravelAgency.Shared.Contracts.Media;

namespace TravelAgency.Chat.Application.Mapping;

internal static class ConversationMessageMapper
{
    public static ConversationMessageDto ToConversationDto(
        this ChatMessage message,
        IReadOnlyDictionary<Guid, string?>? scanByMediaId = null) =>
        new(
            message.Id,
            message.ConversationId,
            message.Seq,
            message.ClientMessageId,
            message.BookingId,
            message.SenderId,
            message.SenderName,
            message.SenderRole.ToString(),
            message.Text,
            message.Kind.ToString(),
            message.CreatedAt,
            EventOf(message),
            AttachmentsOf(message, scanByMediaId));

    private static IReadOnlyList<ConversationAttachmentDto>? AttachmentsOf(
        ChatMessage message,
        IReadOnlyDictionary<Guid, string?>? scanByMediaId)
    {
        if (message.Attachments is not { Count: > 0 })
            return null;

        var result = new List<ConversationAttachmentDto>(message.Attachments.Count);
        foreach (var attachment in message.Attachments)
            result.Add(ToDto(attachment, scanByMediaId));

        return result;
    }

    private static ConversationAttachmentDto ToDto(
        ChatAttachment attachment,
        IReadOnlyDictionary<Guid, string?>? scanByMediaId)
    {
        string? scan = null;
        if (scanByMediaId is not null && scanByMediaId.TryGetValue(attachment.MediaId, out var live))
            scan = string.IsNullOrEmpty(live) ? null : live;

        var blocked = string.Equals(scan, MediaScanStatuses.Blocked, StringComparison.Ordinal);
        return new ConversationAttachmentDto(
            attachment.MediaId,
            blocked ? null : attachment.FileName,
            attachment.SizeBytes,
            attachment.ContentType,
            attachment.Kind == AttachmentKind.Image ? "image" : "file",
            scan);
    }

    private static ConversationEventDto? EventOf(ChatMessage message)
    {
        if (string.IsNullOrEmpty(message.EventType))
            return null;

        JsonElement data;
        try
        {
            using var document = JsonDocument.Parse(
                string.IsNullOrWhiteSpace(message.EventData) ? "null" : message.EventData);
            data = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var document = JsonDocument.Parse("null");
            data = document.RootElement.Clone();
        }

        return new ConversationEventDto(message.EventType, data);
    }
}
