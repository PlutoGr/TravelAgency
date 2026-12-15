using System.Text.Json;

namespace TravelAgency.Chat.Application.DTOs;

public sealed record ConversationHeaderDto(string Title, Guid? ManagerId, string? ManagerName);

public sealed record ConversationBookingDto(
    Guid Id,
    string Status,
    Guid? AssignedManagerId,
    DateTime CreatedAt);

public sealed record ConversationListItemDto(
    Guid Id,
    Guid ClientId,
    string ClientName,
    string LastMessageText,
    DateTime? LastMessageAt,
    int UnreadCount,
    Guid? ManagerId,
    string ManagerName);

public sealed record ConversationListDto(
    IReadOnlyList<ConversationListItemDto> Items,
    string? NextCursor);

public sealed record ConversationDetailsDto(
    Guid? Id,
    Guid ClientId,
    string ClientName,
    bool Exists,
    ConversationHeaderDto Header,
    IReadOnlyList<ConversationBookingDto> Bookings,
    long ClientReadSeq,
    long AgencyReadSeq,
    Guid? AgencyReadBy,
    int UnreadCount);

public sealed record ConversationEventDto(string Type, JsonElement Data);

public sealed record ConversationMessageDto(
    Guid Id,
    Guid ConversationId,
    long Seq,
    string? ClientMessageId,
    Guid? BookingId,
    string SenderId,
    string SenderName,
    string SenderRole,
    string Text,
    string Kind,
    DateTime CreatedAt,
    ConversationEventDto? Event = null,
    IReadOnlyList<ConversationAttachmentDto>? Attachments = null);

public sealed record ConversationAttachmentDto(
    Guid MediaId,
    string? FileName,
    long SizeBytes,
    string ContentType,
    string Kind,
    string? ScanStatus);

public sealed record MessagePageDto(
    IReadOnlyList<ConversationMessageDto> Messages,
    bool HasMoreBefore,
    bool HasMoreAfter);

public sealed record ConversationSearchDto(IReadOnlyList<long> Seqs, int Total);

public sealed record ReadStateDto(long ClientReadSeq, long AgencyReadSeq, Guid? AgencyReadBy);

public sealed record StaffUnreadDto(int Mine, int All, int Total);

public sealed record ClientUnreadDto(int Count);

public sealed record SendConversationMessageBody(
    string? ClientMessageId,
    string? Text,
    Guid? BookingId,
    IReadOnlyList<Guid>? AttachmentIds = null);

public sealed record MarkConversationReadBody(long? UpToSeq);
