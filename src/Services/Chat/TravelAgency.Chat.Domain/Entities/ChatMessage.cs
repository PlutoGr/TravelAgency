using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Exceptions;
using TravelAgency.Chat.Domain.ValueObjects;

namespace TravelAgency.Chat.Domain.Entities;

public class ChatMessage
{
    public const int MaxSenderIdLength = 100;
    public const int MaxSenderNameLength = 200;
    public const int MaxClientMessageIdLength = 100;
    public const int MaxEventKeyLength = 200;
    public const int MaxEventTypeLength = 100;
    public const int MaxExternalMessageIdLength = 200;
    public const string SystemSenderId = "00000000-0000-0000-0000-000000000001";
    public const string SystemSenderName = "Турагентство";

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }
    public long Seq { get; private set; }
    public Guid? BookingId { get; private set; }
    public string? ClientMessageId { get; private set; }
    /// <summary>Stored as string (max 100) in DB per MessageEntityConfiguration.</summary>
    public string SenderId { get; private set; } = string.Empty;
    public string SenderName { get; private set; } = string.Empty;
    public SenderRole SenderRole { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public IReadOnlyList<ChatAttachment>? Attachments { get; private set; }
    public MessageKind Kind { get; private set; }
    public string? EventKey { get; private set; }
    public string? EventType { get; private set; }
    public string? EventData { get; private set; }
    public MessageChannel Channel { get; private set; }
    public string? ExternalMessageId { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private ChatMessage() { }

    public static ChatMessage Create(
        Guid conversationId,
        long seq,
        string senderId,
        string senderName,
        SenderRole senderRole,
        string text,
        TimeProvider clock,
        Guid? bookingId = null,
        string? clientMessageId = null,
        IReadOnlyList<ChatAttachment>? attachments = null,
        MessageKind kind = MessageKind.Human,
        string? eventKey = null,
        MessageChannel channel = MessageChannel.Site,
        string? externalMessageId = null,
        DateTime? occurredAt = null,
        string? eventType = null,
        string? eventData = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var createdAt = occurredAt ?? UtcFrom(clock);
        return CreateAt(
            conversationId,
            seq,
            senderId,
            senderName,
            senderRole,
            text,
            createdAt,
            bookingId,
            clientMessageId,
            attachments,
            kind,
            eventKey,
            channel,
            externalMessageId,
            eventType,
            eventData);
    }

    public static string? NormalizeOptional(string? value, int maxLength, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
            throw new ChatDomainException($"{fieldName} must not exceed {maxLength} characters.");

        return trimmed;
    }

    public IReadOnlyList<string>? LegacyAttachmentIds()
    {
        if (Attachments is not { Count: > 0 })
            return null;

        return Attachments.Select(attachment => attachment.MediaId.ToString("D")).ToList();
    }

    private static ChatMessage CreateAt(
        Guid conversationId,
        long seq,
        string senderId,
        string senderName,
        SenderRole senderRole,
        string text,
        DateTime createdAtUtc,
        Guid? bookingId,
        string? clientMessageId,
        IReadOnlyList<ChatAttachment>? attachments,
        MessageKind kind,
        string? eventKey,
        MessageChannel channel,
        string? externalMessageId,
        string? eventType,
        string? eventData)
    {
        if (conversationId == Guid.Empty)
            throw new ChatDomainException("ConversationId must not be empty.");

        if (seq < 1)
            throw new ChatDomainException("Seq must be positive.");

        if (bookingId == Guid.Empty)
            throw new ChatDomainException("BookingId must not be empty.");

        if (string.IsNullOrWhiteSpace(senderId))
            throw new ChatDomainException("SenderId must not be null or empty.");

        if (senderId.Length > MaxSenderIdLength)
            throw new ChatDomainException($"SenderId must not exceed {MaxSenderIdLength} characters.");

        if (string.IsNullOrWhiteSpace(senderName))
            throw new ChatDomainException("SenderName must not be null or empty.");

        if (senderName.Length > MaxSenderNameLength)
            throw new ChatDomainException($"SenderName must not exceed {MaxSenderNameLength} characters.");

        if (!Enum.IsDefined(senderRole))
            throw new ChatDomainException($"Invalid SenderRole: {senderRole}.");

        if (text is null)
            throw new ChatDomainException("Text must not be null.");

        if (attachments is not null && attachments.Any(attachment => attachment is null))
            throw new ChatDomainException("Attachments must not contain null.");

        var storedAttachments = attachments is { Count: > 0 } ? attachments.ToList() : null;
        if (string.IsNullOrWhiteSpace(text) && storedAttachments is null)
            throw new ChatDomainException("Text or attachments must be provided.");

        if (!Enum.IsDefined(kind))
            throw new ChatDomainException($"Invalid message kind: {kind}.");

        if (!Enum.IsDefined(channel))
            throw new ChatDomainException($"Invalid message channel: {channel}.");

        if (createdAtUtc.Kind != DateTimeKind.Utc)
            throw new ChatDomainException("Message time must be UTC.");

        return new ChatMessage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversationId,
            Seq = seq,
            BookingId = bookingId,
            ClientMessageId = NormalizeOptional(clientMessageId, MaxClientMessageIdLength, nameof(ClientMessageId)),
            SenderId = senderId,
            SenderName = senderName,
            SenderRole = senderRole,
            Text = text,
            Attachments = storedAttachments,
            Kind = kind,
            EventKey = NormalizeOptional(eventKey, MaxEventKeyLength, nameof(EventKey)),
            EventType = NormalizeOptional(eventType, MaxEventTypeLength, nameof(EventType)),
            EventData = string.IsNullOrWhiteSpace(eventData) ? null : eventData,
            Channel = channel,
            ExternalMessageId = NormalizeOptional(externalMessageId, MaxExternalMessageIdLength, nameof(ExternalMessageId)),
            CreatedAt = createdAtUtc
        };
    }

    private static DateTime UtcFrom(TimeProvider clock)
    {
        var utc = clock.GetUtcNow().UtcDateTime;
        return utc.Kind == DateTimeKind.Utc ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
    }
}
