using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.ValueObjects;

namespace TravelAgency.Chat.Domain.Models;

/// <summary>Данные нового сообщения. Номер внутри чата назначает хранилище.</summary>
public sealed record AppendChatMessage(
    Guid ClientId,
    string ClientName,
    string SenderId,
    string SenderName,
    SenderRole SenderRole,
    string Text,
    Guid? BookingId = null,
    string? ClientMessageId = null,
    IReadOnlyList<ChatAttachment>? Attachments = null,
    MessageKind Kind = MessageKind.Human,
    string? EventKey = null,
    MessageChannel Channel = MessageChannel.Site,
    string? ExternalMessageId = null,
    DateTime? OccurredAt = null,
    string? EventType = null,
    string? EventDataJson = null);
