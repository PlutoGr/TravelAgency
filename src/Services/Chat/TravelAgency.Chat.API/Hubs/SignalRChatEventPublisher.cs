using Microsoft.AspNetCore.SignalR;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.DTOs;

namespace TravelAgency.Chat.API.Hubs;

public sealed class SignalRChatEventPublisher(IHubContext<ChatHub> hub) : IChatEventPublisher
{
    public Task MessageCreatedAsync(
        Guid conversationId,
        Guid clientId,
        ConversationMessageDto message,
        CancellationToken ct = default) =>
        Task.WhenAll(
            hub.Clients.Group(ChatRealtimeNames.Conversation(conversationId))
                .SendAsync(ChatRealtimeNames.MessageCreated, conversationId, message, ct),
            hub.Clients.Group(ChatRealtimeNames.Staff)
                .SendAsync(ChatRealtimeNames.MessageCreated, conversationId, message, ct),
            hub.Clients.Group(ChatRealtimeNames.User(clientId))
                .SendAsync(ChatRealtimeNames.MessageCreated, conversationId, message, ct));

    public Task ReadUpToAsync(
        Guid conversationId,
        Guid clientId,
        string side,
        long seq,
        CancellationToken ct = default) =>
        Task.WhenAll(
            hub.Clients.Group(ChatRealtimeNames.Conversation(conversationId))
                .SendAsync(ChatRealtimeNames.ReadUpTo, conversationId, side, seq, ct),
            hub.Clients.Group(ChatRealtimeNames.Staff)
                .SendAsync(ChatRealtimeNames.ReadUpTo, conversationId, side, seq, ct),
            hub.Clients.Group(ChatRealtimeNames.User(clientId))
                .SendAsync(ChatRealtimeNames.ReadUpTo, conversationId, side, seq, ct));

    public Task ConversationUpdatedAsync(Guid conversationId, Guid clientId, CancellationToken ct = default) =>
        Task.WhenAll(
            hub.Clients.Group(ChatRealtimeNames.Staff)
                .SendAsync(ChatRealtimeNames.ConversationUpdated, conversationId, ct),
            hub.Clients.Group(ChatRealtimeNames.User(clientId))
                .SendAsync(ChatRealtimeNames.ConversationUpdated, conversationId, ct));
}
