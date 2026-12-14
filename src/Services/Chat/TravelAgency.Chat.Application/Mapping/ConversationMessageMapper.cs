using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Domain.Entities;

namespace TravelAgency.Chat.Application.Mapping;

internal static class ConversationMessageMapper
{
    public static ConversationMessageDto ToConversationDto(this ChatMessage message) =>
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
            message.CreatedAt);
}
