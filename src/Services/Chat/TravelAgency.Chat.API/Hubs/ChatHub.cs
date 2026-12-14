using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Features.Messages.Commands.SendMessage;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Authorization;
using TravelAgency.Shared.Infrastructure.Authorization;

namespace TravelAgency.Chat.API.Hubs;

// Любой подтверждённый пользователь: неизвестная роль остаётся только в user:{id}.
[Authorize]
public class ChatHub(
    IMediator mediator,
    IBookingGrpcClient bookingGrpcClient,
    IChatConversationRepository conversations,
    IChatPresenceRepository presence,
    IIdentityGrpcClient identity,
    ChatConnectionRegistry registry,
    TypingGate typing,
    TimeProvider clock,
    ILogger<ChatHub> logger) : Hub
{
    private const string JoinedKey = "chat.joined";
    private const string AuthorNameKey = "chat.authorName";

    public override async Task OnConnectedAsync()
    {
        var (userId, role) = Caller();
        if (userId != Guid.Empty)
        {
            var kind = KindOf(role);
            await Groups.AddToGroupAsync(Context.ConnectionId, ChatRealtimeNames.User(userId), Context.ConnectionAborted);
            if (kind == ChatConnectionKind.Client)
                await Groups.AddToGroupAsync(Context.ConnectionId, ChatRealtimeNames.Clients, Context.ConnectionAborted);
            else if (kind == ChatConnectionKind.Staff)
                await Groups.AddToGroupAsync(Context.ConnectionId, ChatRealtimeNames.Staff, Context.ConnectionAborted);

            var change = registry.Track(userId, Context.ConnectionId, kind);
            await PublishPresenceAsync(change);
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var (userId, _) = Caller();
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
        var (userId, role) = Caller();
        var conversation = await conversations.FindByIdAsync(conversationId, Context.ConnectionAborted);
        if (conversation is null || !ChatAccessPolicy.CanRead(role, userId, conversation.ClientId))
            throw new HubException("Нет доступа к этому чату.");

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

        if (!typing.TryAdmit(Context.ConnectionId, conversationId, clock))
            return;

        var (userId, role) = Caller();
        var side = ChatAccessPolicy.IsClient(role) ? ChatRealtimeNames.ClientSide : ChatRealtimeNames.Agency;
        var name = await AuthorNameAsync(userId);
        await Clients.OthersInGroup(ChatRealtimeNames.Conversation(conversationId))
            .SendAsync(ChatRealtimeNames.Typing, conversationId, side, name, Context.ConnectionAborted);
    }

    public async Task JoinBookingGroup(Guid bookingId)
    {
        await EnsureBookingAccessAsync(bookingId);
        await Groups.AddToGroupAsync(Context.ConnectionId, ChatRealtimeNames.Booking(bookingId), Context.ConnectionAborted);
    }

    public async Task SendMessage(Guid bookingId, string text, IReadOnlyList<string>? attachments = null)
    {
        await EnsureCanWriteAsync(bookingId);
        var message = await mediator.Send(new SendMessageCommand(bookingId, text, attachments), Context.ConnectionAborted);
        try
        {
            await Clients.Group(ChatRealtimeNames.Booking(bookingId))
                .SendAsync(ChatRealtimeNames.MessageReceived, message, Context.ConnectionAborted);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Не удалось разослать {Operation} {SubjectId}", ChatRealtimeNames.MessageReceived, message.Id);
        }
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
                    await Clients.Group(ChatRealtimeNames.Staff).SendAsync(
                        ChatRealtimeNames.Presence,
                        change.UserId,
                        change.UserOnline,
                        change.UserOnline ? null : change.LastSeenAt);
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

    private (Guid UserId, string Role) Caller()
    {
        var user = Context.User;
        var userId = user is null ? Guid.Empty : SessionRevocationMiddleware.ReadUserId(user);
        var role = user?.FindFirst(ClaimTypes.Role)?.Value
            ?? user?.FindFirst("role")?.Value
            ?? string.Empty;
        return (userId, role);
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

    private async Task EnsureBookingAccessAsync(Guid bookingId)
    {
        var userId = Caller().UserId;
        var canAccess = await bookingGrpcClient.ValidateBookingAccessAsync(bookingId, userId, Context.ConnectionAborted);
        if (!canAccess)
            throw new HubException("You do not have access to this booking.");
    }

    private async Task EnsureCanWriteAsync(Guid bookingId)
    {
        var userId = Caller().UserId;
        var canWrite = await bookingGrpcClient.CanWriteBookingAsync(bookingId, userId, Context.ConnectionAborted);
        if (!canWrite)
            throw new HubException("You do not have permission to write in this booking.");
    }
}
