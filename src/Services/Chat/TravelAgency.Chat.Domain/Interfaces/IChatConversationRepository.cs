using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Models;

namespace TravelAgency.Chat.Domain.Interfaces;

public interface IChatConversationRepository
{
    Task<ChatConversation?> FindByIdAsync(Guid id, CancellationToken ct = default);

    Task<ChatConversation?> FindByClientIdAsync(Guid clientId, CancellationToken ct = default);

    /// <summary>Идентификаторы клиентов всех чатов. Нужны, чтобы отфильтровать «Общие» до страницы.</summary>
    Task<IReadOnlyList<Guid>> ListClientIdsAsync(CancellationToken ct = default);

    /// <summary>
    /// clientIds == null — все чаты. Пустой набор — пустая страница.
    /// Порядок: время последнего сообщения по убыванию, при равенстве идентификатор по убыванию.
    /// ilikePattern, если задан, оставляет чаты с совпадением имени клиента или текста сообщения человека.
    /// </summary>
    Task<ConversationListPage> ListAsync(
        IReadOnlyCollection<Guid>? clientIds,
        int limit,
        DateTime? cursorLastMessageAtUtc,
        Guid? cursorId,
        CancellationToken ct = default,
        string? ilikePattern = null);

    /// <summary>
    /// Сообщения людей, чей текст или имя файла содержит шаблон ILIKE. Номера по возрастанию.
    /// </summary>
    Task<IReadOnlyList<ChatMessage>> SearchHumanMessagesAsync(
        Guid conversationId,
        string ilikePattern,
        Guid? bookingId,
        bool withoutBooking,
        CancellationToken ct = default);

    Task<IReadOnlyDictionary<Guid, string>> LastMessageTextsAsync(
        IReadOnlyCollection<Guid> conversationIds,
        CancellationToken ct = default);

    Task<IReadOnlyDictionary<Guid, int>> CountStaffUnreadByConversationAsync(
        IReadOnlyCollection<Guid> conversationIds,
        CancellationToken ct = default);

    Task<IReadOnlyDictionary<Guid, int>> CountStaffUnreadByClientAsync(CancellationToken ct = default);

    Task<int> CountClientUnreadAsync(Guid conversationId, long clientReadSeq, CancellationToken ct = default);

    Task<MessageListPage> ListMessagesAsync(Guid conversationId, MessageWindow window, CancellationToken ct = default);

    /// <summary>Блокирует строку чата и сдвигает курсор. Пусто, если чата нет.</summary>
    Task<ChatConversation?> AdvanceReadAsync(
        Guid conversationId,
        ConversationReadSide side,
        long upToSeq,
        Guid readerId,
        CancellationToken ct = default);

    Task RememberClientNamesAsync(
        IReadOnlyDictionary<Guid, string> namesByConversationId,
        CancellationToken ct = default);
}
