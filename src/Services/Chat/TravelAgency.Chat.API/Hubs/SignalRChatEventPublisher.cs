using Microsoft.AspNetCore.SignalR;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Exceptions;

namespace TravelAgency.Chat.API.Hubs;

public sealed class SignalRChatEventPublisher(
    IHubContext<ChatHub> hub,
    ChatConnectionRegistry registry,
    IServiceScopeFactory scopes) : IChatEventPublisher
{
    public Task MessageCreatedAsync(
        Guid conversationId,
        Guid clientId,
        ConversationMessageDto message,
        CancellationToken ct = default) =>
        PublishAsync(
            conversationId,
            clientId,
            ChatRealtimeNames.MessageCreated,
            [conversationId, message],
            ct);

    public Task ReadUpToAsync(
        Guid conversationId,
        Guid clientId,
        string side,
        long seq,
        CancellationToken ct = default) =>
        PublishAsync(
            conversationId,
            clientId,
            ChatRealtimeNames.ReadUpTo,
            [conversationId, side, seq],
            ct);

    public Task ConversationUpdatedAsync(Guid conversationId, Guid clientId, CancellationToken ct = default) =>
        PublishStaffAndClientAsync(conversationId, clientId, ChatRealtimeNames.ConversationUpdated, [conversationId], ct);

    private async Task PublishAsync(
        Guid conversationId,
        Guid clientId,
        string method,
        object?[] args,
        CancellationToken ct)
    {
        // Группа чата проверяется только при JoinConversation. Содержимое уходит
        // сотрудникам после повторной проверки доступа и клиенту в user:{id}.
        await PublishStaffAndClientAsync(conversationId, clientId, method, args, ct, includeClient: true);
    }

    private async Task PublishStaffAndClientAsync(
        Guid conversationId,
        Guid clientId,
        string method,
        object?[] args,
        CancellationToken ct,
        bool includeClient = true)
    {
        var recipients = await StaffRecipientsAsync(clientId, ct);
        if (recipients.Count > 0)
            await hub.Clients.Clients(recipients).SendCoreAsync(method, args, ct);

        if (includeClient)
        {
            await hub.Clients.Group(ChatRealtimeNames.User(clientId))
                .SendCoreAsync(method, args, ct);
        }
    }

    private async Task<IReadOnlyList<string>> StaffRecipientsAsync(Guid clientId, CancellationToken ct)
    {
        var sessions = registry.StaffSessions();
        if (sessions.Count == 0)
            return [];

        var allowed = new List<string>();
        var pending = new List<StaffChatSession>();
        foreach (var session in sessions)
        {
            if (ChatAccessPolicy.SeesAllChats(session.Role, session.Rights))
                allowed.Add(session.ConnectionId);
            else if (ChatAccessPolicy.NeedsClientPicture(session.Role, session.Rights))
                pending.Add(session);
        }

        if (pending.Count == 0)
            return allowed;

        await using var scope = scopes.CreateAsyncScope();
        var access = scope.ServiceProvider.GetRequiredService<ChatAccessGuard>();
        foreach (var session in pending)
        {
            try
            {
                if (await access.CanAccessAsync(session.Role, session.UserId, session.Rights, clientId, ct))
                    allowed.Add(session.ConnectionId);
            }
            catch (ServiceUnavailableException)
            {
                // Без картины клиента чужой чат сотруднику без права 1 не отдаём.
            }
        }

        return allowed;
    }
}
