using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Models;

namespace TravelAgency.Chat.Domain.Interfaces;

public interface IChatMessageRepository
{
    Task<IReadOnlyList<ChatMessage>> GetByBookingIdAsync(Guid bookingId, CancellationToken ct = default);

    /// <summary>Уже сохранённое сообщение этого автора с тем же client_message_id. Пусто, если чата или сообщения нет.</summary>
    Task<ChatMessage?> FindByClientMessageAsync(
        Guid clientId,
        string senderId,
        string clientMessageId,
        CancellationToken ct = default);

    /// <summary>
    /// Находит или создаёт чат клиента и сохраняет сообщение.
    /// Номер выдаётся в той же транзакции. Повтор с тем же client_message_id того же автора возвращает уже сохранённое сообщение.
    /// </summary>
    Task<ChatMessage> AppendAsync(AppendChatMessage message, CancellationToken ct = default);
}
