using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Models;

namespace TravelAgency.Chat.Domain.Interfaces;

public interface IChatMessageRepository
{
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

    /// <summary>
    /// Как <see cref="AppendAsync"/>, и сообщает, создана строка или возвращена уже сохранённая.
    /// Повторный event_key не занимает новый seq.
    /// </summary>
    Task<AppendedChatMessage> AppendTrackedAsync(AppendChatMessage message, CancellationToken ct = default);

    /// <summary>Какие из переданных файлов уже есть во вложениях сообщений.</summary>
    Task<IReadOnlySet<Guid>> ListReferencedMediaIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct = default);
}
