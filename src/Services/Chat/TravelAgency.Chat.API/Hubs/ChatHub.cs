using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Authorization;
using TravelAgency.Shared.Infrastructure.Authorization;

namespace TravelAgency.Chat.API.Hubs;

// Любой подтверждённый пользователь: неизвестная роль остаётся только в user:{id}.
[Authorize]
public class ChatHub(
    IChatConversationRepository conversations,
    IChatPresenceRepository presence,
    IIdentityGrpcClient identity,
    ChatConnectionRegistry registry,
    ChatAccessGuard access,
    TypingGate typing,
    TimeProvider clock,
    ILogger<ChatHub> logger) : Hub
{
    private const string JoinedKey = "chat.joined";
    private const string AuthorNameKey = "chat.authorName";

    public override async Task OnConnectedAsync()
    {
        var (userId, role, rights) = Caller();
        if (userId != Guid.Empty)
        {
            var kind = KindOf(role);
            await Groups.AddToGroupAsync(Context.ConnectionId, ChatRealtimeNames.User(userId), Context.ConnectionAborted);
            if (kind == ChatConnectionKind.Client)
                await Groups.AddToGroupAsync(Context.ConnectionId, ChatRealtimeNames.Clients, Context.ConnectionAborted);
            else if (kind == ChatConnectionKind.Staff)
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, ChatRealtimeNames.Staff, Context.ConnectionAborted);
                registry.RememberStaff(Context.ConnectionId, userId, role, rights);
            }

            var change = registry.Track(userId, Context.ConnectionId, kind);
            await PublishPresenceAsync(change);
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var (userId, _, _) = Caller();
        registry.ForgetStaff(Context.ConnectionId);
        if (userId != Guid.Empty)
        {
            var change = registry.Untrack(userId, Context.ConnectionId);
            typing.Forget(Context.ConnectionId);
            await PublishPresenceAsync(change);
        }

        await base.OnDisconnectedAsync(exception);
    }

    public async Task JoinConversation(Guid conversationId)
    {
        var (userId, role, rights) = Caller();
        var conversation = await conversations.FindByIdAsync(conversationId, Context.ConnectionAborted);
        if (conversation is null)
            throw new HubException("Нет доступа к этому чату.");

        try
        {
            await access.EnsureCanReadAsync(role, userId, rights, conversation.ClientId, Context.ConnectionAborted);
        }
        catch (ServiceUnavailableException exception)
        {
            throw new HubException(exception.Message);
        }
        catch (ForbiddenException)
        {
            throw new HubException("Нет доступа к этому чату.");
        }

        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            ChatRealtimeNames.Conversation(conversationId),
            Context.ConnectionAborted);
        Joined().Add(conversationId);
        await SendCounterpartPresenceAsync(conversation, role);
    }

    public async Task LeaveConversation(Guid conversationId)
    {
        Joined().Remove(conversationId);
        await Groups.RemoveFromGroupAsync(
            Context.ConnectionId,
            ChatRealtimeNames.Conversation(conversationId),
            Context.ConnectionAborted);
    }

    public async Task Typing(Guid conversationId)
    {
        if (!Joined().Contains(conversationId))
            throw new HubException("Сначала нужно войти в чат.");

        var conversation = await conversations.FindByIdAsync(conversationId, Context.ConnectionAborted);
        var (userId, role, rights) = Caller();
        if (conversation is null)
            throw new HubException("Нет доступа к этому чату.");

        try
        {
            await access.EnsureCanReadAsync(role, userId, rights, conversation.ClientId, Context.ConnectionAborted);
        }
        catch (ServiceUnavailableException exception)
        {
            throw new HubException(exception.Message);
        }
        catch (ForbiddenException)
        {
            Joined().Remove(conversationId);
            await Groups.RemoveFromGroupAsync(
                Context.ConnectionId,
                ChatRealtimeNames.Conversation(conversationId),
                Context.ConnectionAborted);
            throw new HubException("Нет доступа к этому чату.");
        }

        if (!typing.TryAdmit(Context.ConnectionId, conversationId, clock))
            return;

        var side = ChatAccessPolicy.IsClient(role) ? ChatRealtimeNames.ClientSide : ChatRealtimeNames.Agency;
        var name = await AuthorNameAsync(userId);
        await PublishTypingAsync(conversationId, conversation.ClientId, role, side, name);
    }

    private async Task PublishPresenceAsync(ChatConnectionChange? change)
    {
        if (change is null)
            return;

        if (change.RecordVisit && change.LastSeenAt is DateTime seenAt)
        {
            try
            {
                await presence.RecordVisitAsync(
                    change.UserId,
                    seenAt,
                    change.Kind == ChatConnectionKind.Staff,
                    CancellationToken.None);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Не удалось записать визит {UserId}", change.UserId);
            }
        }

        try
        {
            await registry.ExclusivePresenceAsync(async () =>
            {
                // Запись визита могла задержаться. За это время соединение уже перешло в другое состояние,
                // и рассылать устаревший переход нельзя: нового пересечения нуля не будет.
                if (change.NotifyUser && registry.AdmitUserPresence(change.UserId, change.Sequence, change.UserOnline))
                {
                    var recipients = await StaffWhoCanSeeAsync(change.UserId, CancellationToken.None);
                    if (recipients.Count > 0)
                    {
                        await Clients.Clients(recipients).SendAsync(
                            ChatRealtimeNames.Presence,
                            change.UserId,
                            change.UserOnline,
                            change.UserOnline ? null : change.LastSeenAt);
                    }
                }

                if (change.AgencyEdge && registry.AdmitAgencyPresence(change.Sequence, change.AgencyOnline))
                {
                    await Clients.Group(ChatRealtimeNames.Clients).SendAsync(
                        ChatRealtimeNames.Presence,
                        ChatRealtimeNames.Agency,
                        change.AgencyOnline,
                        change.AgencyOnline ? null : change.LastSeenAt);
                }
            });
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Не удалось разослать {Operation} {SubjectId}", ChatRealtimeNames.Presence, change.UserId);
        }
    }

    private Task SendCounterpartPresenceAsync(ChatConversation conversation, string role) =>
        registry.ExclusivePresenceAsync(() => SendCounterpartPresenceCoreAsync(conversation, role));

    private async Task SendCounterpartPresenceCoreAsync(ChatConversation conversation, string role)
    {
        if (ChatAccessPolicy.IsClient(role))
        {
            if (registry.IsAgencyOnline)
            {
                await Clients.Caller.SendAsync(ChatRealtimeNames.Presence, ChatRealtimeNames.Agency, true, null);
                return;
            }

            var seen = AsUtc(await presence.LatestStaffVisitAsync(Context.ConnectionAborted));
            if (registry.IsAgencyOnline)
            {
                await Clients.Caller.SendAsync(ChatRealtimeNames.Presence, ChatRealtimeNames.Agency, true, null);
                return;
            }

            await Clients.Caller.SendAsync(ChatRealtimeNames.Presence, ChatRealtimeNames.Agency, false, seen);
            return;
        }

        if (!ChatAccessPolicy.CanManageConversations(role))
            return;

        if (registry.IsOnline(conversation.ClientId))
        {
            await Clients.Caller.SendAsync(ChatRealtimeNames.Presence, conversation.ClientId, true, null);
            return;
        }

        var visit = AsUtc(await presence.FindVisitAsync(conversation.ClientId, Context.ConnectionAborted));
        if (registry.IsOnline(conversation.ClientId))
        {
            await Clients.Caller.SendAsync(ChatRealtimeNames.Presence, conversation.ClientId, true, null);
            return;
        }

        await Clients.Caller.SendAsync(ChatRealtimeNames.Presence, conversation.ClientId, false, visit);
    }

    private async Task<string> AuthorNameAsync(Guid userId)
    {
        if (Context.Items.TryGetValue(AuthorNameKey, out var cached) && cached is string known)
            return known;

        var lookup = await identity.GetUserAsync(userId, Context.ConnectionAborted);
        if (lookup.Status == IdentityLookupStatus.Unavailable)
            return string.Empty;

        var name = lookup.Status == IdentityLookupStatus.Found ? lookup.DisplayName : string.Empty;
        Context.Items[AuthorNameKey] = name;
        return name;
    }

    private HashSet<Guid> Joined()
    {
        if (Context.Items.TryGetValue(JoinedKey, out var value) && value is HashSet<Guid> joined)
            return joined;

        var created = new HashSet<Guid>();
        Context.Items[JoinedKey] = created;
        return created;
    }

    private async Task PublishTypingAsync(
        Guid conversationId,
        Guid clientId,
        string role,
        string side,
        string name)
    {
        var recipients = (await StaffWhoCanSeeAsync(clientId, Context.ConnectionAborted))
            .Where(connectionId => connectionId != Context.ConnectionId)
            .ToList();
        if (recipients.Count > 0)
        {
            await Clients.Clients(recipients).SendAsync(
                ChatRealtimeNames.Typing,
                conversationId,
                side,
                name,
                Context.ConnectionAborted);
        }

        if (ChatAccessPolicy.IsClient(role))
        {
            await Clients.GroupExcept(ChatRealtimeNames.User(clientId), [Context.ConnectionId])
                .SendAsync(ChatRealtimeNames.Typing, conversationId, side, name, Context.ConnectionAborted);
            return;
        }

        await Clients.Group(ChatRealtimeNames.User(clientId))
            .SendAsync(ChatRealtimeNames.Typing, conversationId, side, name, Context.ConnectionAborted);
    }

    private async Task<IReadOnlyList<string>> StaffWhoCanSeeAsync(Guid clientId, CancellationToken ct)
    {
        var allowed = new List<string>();
        foreach (var session in registry.StaffSessions())
        {
            if (ChatAccessPolicy.SeesAllChats(session.Role, session.Rights))
            {
                allowed.Add(session.ConnectionId);
                continue;
            }

            if (!ChatAccessPolicy.NeedsClientPicture(session.Role, session.Rights))
                continue;

            try
            {
                if (await access.CanAccessAsync(
                        session.Role,
                        session.UserId,
                        session.Rights,
                        clientId,
                        ct))
                    allowed.Add(session.ConnectionId);
            }
            catch (ServiceUnavailableException)
            {
                // Без картины клиента чужой чат сотруднику без права 1 не отдаём.
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
        }

        return allowed;
    }

    private (Guid UserId, string Role, IReadOnlyList<string> Rights) Caller()
    {
        var user = Context.User;
        var userId = user is null ? Guid.Empty : SessionRevocationMiddleware.ReadUserId(user);
        var role = user?.FindFirst(ClaimTypes.Role)?.Value
            ?? user?.FindFirst("role")?.Value
            ?? string.Empty;
        var rights = ManagerRights.ParseClaimValues(
            user?.FindAll(ManagerRights.ClaimType).Select(claim => claim.Value));
        return (userId, role, rights);
    }

    private static ChatConnectionKind KindOf(string role)
    {
        if (role == AppRoles.Client)
            return ChatConnectionKind.Client;
        if (role is AppRoles.Manager or AppRoles.Admin)
            return ChatConnectionKind.Staff;
        return ChatConnectionKind.Other;
    }

    private static DateTime? AsUtc(DateTime? value)
    {
        if (value is not DateTime time)
            return null;

        return time.Kind switch
        {
            DateTimeKind.Utc => time,
            DateTimeKind.Local => time.ToUniversalTime(),
            _ => DateTime.SpecifyKind(time, DateTimeKind.Utc)
        };
    }
}
