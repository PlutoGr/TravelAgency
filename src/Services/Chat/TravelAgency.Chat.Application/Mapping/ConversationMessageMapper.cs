using System.Text.Json;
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
            message.CreatedAt,
            EventOf(message));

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
