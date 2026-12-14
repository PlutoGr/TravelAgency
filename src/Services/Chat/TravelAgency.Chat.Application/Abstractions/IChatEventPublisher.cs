using TravelAgency.Chat.Application.DTOs;

namespace TravelAgency.Chat.Application.Abstractions;

/// <summary>
/// Рассылка живых событий. Реализация в API, чтобы Application не зависел от SignalR.
/// Сбой не должен всплывать к отправителю: его глушит вызывающий код.
/// </summary>
public interface IChatEventPublisher
{
    Task MessageCreatedAsync(
        Guid conversationId,
        Guid clientId,
        ConversationMessageDto message,
        CancellationToken ct = default);

    Task ReadUpToAsync(
        Guid conversationId,
        Guid clientId,
        string side,
        long seq,
        CancellationToken ct = default);

    Task ConversationUpdatedAsync(Guid conversationId, Guid clientId, CancellationToken ct = default);
}
