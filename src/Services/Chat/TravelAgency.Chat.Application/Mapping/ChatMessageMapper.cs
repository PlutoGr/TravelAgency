using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Domain.Entities;

namespace TravelAgency.Chat.Application.Mapping;

public static class ChatMessageMapper
{
    /// <summary>
    /// Maps a domain ChatMessage to ChatMessageDto.
    /// </summary>
    public static ChatMessageDto ToDto(this ChatMessage message)
    {
        if (message.BookingId is not Guid bookingId)
            throw new InvalidOperationException("Booking chat response requires a booking id.");

        return new ChatMessageDto(
            message.Id,
            bookingId,
            message.SenderId,
            message.SenderName,
            message.SenderRole.ToString(),
            message.Text,
            message.LegacyAttachmentIds(),
            message.CreatedAt);
    }
}
