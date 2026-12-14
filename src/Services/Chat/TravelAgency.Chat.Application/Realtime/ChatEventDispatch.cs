using Microsoft.Extensions.Logging;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.DTOs;

namespace TravelAgency.Chat.Application.Realtime;

internal static class ChatEventDispatch
{
    public static async Task AfterMessageAsync(
        IChatEventPublisher publisher,
        ILogger logger,
        bool conversationCreated,
        Guid conversationId,
        Guid clientId,
        ConversationMessageDto message,
        CancellationToken cancellationToken)
    {
        if (conversationCreated)
        {
            await SafeAsync(
                logger,
                "ConversationUpdated",
                conversationId,
                () => publisher.ConversationUpdatedAsync(conversationId, clientId, cancellationToken));
        }

        await SafeAsync(
            logger,
            "MessageCreated",
            message.Id,
            () => publisher.MessageCreatedAsync(conversationId, clientId, message, cancellationToken));
    }

    public static Task ReadUpToAsync(
        IChatEventPublisher publisher,
        ILogger logger,
        Guid conversationId,
        Guid clientId,
        string side,
        long seq,
        CancellationToken cancellationToken) =>
        SafeAsync(
            logger,
            "ReadUpTo",
            conversationId,
            () => publisher.ReadUpToAsync(conversationId, clientId, side, seq, cancellationToken));

    private static async Task SafeAsync(ILogger logger, string operation, Guid subjectId, Func<Task> publish)
    {
        try
        {
            await publish();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Не удалось разослать {Operation} {SubjectId}", operation, subjectId);
        }
    }
}
