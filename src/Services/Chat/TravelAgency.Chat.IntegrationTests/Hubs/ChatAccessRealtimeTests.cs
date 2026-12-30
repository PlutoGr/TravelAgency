using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Chat.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Hubs;

[Collection("Chat API")]
public sealed class ChatAccessRealtimeTests : IAsyncLifetime
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(400);
    private static readonly DateTime BookingAt = new(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly ChatApiFixture _fixture;

    public ChatAccessRealtimeTests(ChatApiFixture fixture) => _fixture = fixture;

    public Task InitializeAsync()
    {
        _fixture.Factory.ApplyConversationClientDefaults();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _fixture.Factory.IdentityGrpcClientMock.Reset();
        _fixture.Factory.BookingGrpcClientMock.Reset();
        _fixture.Factory.ApplyConversationClientDefaults();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ForeignChatEvents_ReachOthersClientsAndAssigned_SkipManagerWithoutRight()
    {
        var assigned = Guid.NewGuid();
        var withoutRight = Guid.NewGuid();
        var withRight = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        await Seed(clientId);
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(assigned, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Ok([clientId]));
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(withoutRight, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Ok([]));
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<ClientBookingSnapshot>.Ok(
            [
                new ClientBookingSnapshot(Guid.NewGuid(), clientId, "InProgress", assigned, BookingAt)
            ]));
        StubManager(assigned);
        StubManager(withoutRight);
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUsersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                IdentityUsersLookup.Ok(ids.Select(id =>
                    new IdentityUserLookup(IdentityLookupStatus.Found, id, "Менеджер", AppRoles.Manager)).ToList()));

        await using var assignedLive = await Connect(assigned, AppRoles.Manager, []);
        await using var hidden = await Connect(withoutRight, AppRoles.Manager, []);
        await using var open = await Connect(withRight, AppRoles.Manager, [ManagerRights.OthersClients]);
        await using var admin = await Connect(adminId, AppRoles.Admin, ManagerRights.All);
        await using var client = await Connect(clientId, AppRoles.Client, []);

        SetUser(clientId, AppRoles.Client, []);
        StubIdentity(clientId, "Клиент", AppRoles.Client);
        using var http = Http(clientId, AppRoles.Client, []);
        var response = await http.PostAsJsonAsync(
            "/chat/conversations/me/messages",
            new SendConversationMessageBody("rt-1", "секрет чужого чата", null));
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        var sent = await response.Content.ReadFromJsonAsync<ConversationMessageDto>();

        await Wait(assignedLive.Messages, item => item.Id == sent!.Id);
        await Wait(open.Messages, item => item.Id == sent!.Id);
        await Wait(admin.Messages, item => item.Id == sent!.Id);
        await Wait(client.Messages, item => item.Id == sent!.Id);
        await NotSeen(hidden.Messages, item => item.Id == sent!.Id);
    }

    [Fact]
    public async Task JoinedFreeChat_StopsDeliveryAfterClientBecomesForeign()
    {
        var assigned = Guid.NewGuid();
        var withoutRight = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        var conversationId = await Seed(clientId);
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(withoutRight, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Ok([]));
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<ClientBookingSnapshot>.Ok([]));

        await using var staff = await Connect(withoutRight, AppRoles.Manager, []);
        await staff.Connection.InvokeAsync("JoinConversation", conversationId);

        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<ClientBookingSnapshot>.Ok(
            [
                new ClientBookingSnapshot(Guid.NewGuid(), clientId, "InProgress", assigned, BookingAt)
            ]));
        StubManager(assigned);
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUsersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                IdentityUsersLookup.Ok(ids.Select(id =>
                    new IdentityUserLookup(IdentityLookupStatus.Found, id, "Менеджер", AppRoles.Manager)).ToList()));

        SetUser(clientId, AppRoles.Client, []);
        StubIdentity(clientId, "Клиент", AppRoles.Client);
        using var http = Http(clientId, AppRoles.Client, []);
        var response = await http.PostAsJsonAsync(
            "/chat/conversations/me/messages",
            new SendConversationMessageBody("rt-lost", "уже чужой", null));
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        var sent = await response.Content.ReadFromJsonAsync<ConversationMessageDto>();
        await NotSeen(staff.Messages, item => item.Id == sent!.Id);

        var typing = async () => await staff.Connection.InvokeAsync("Typing", conversationId);
        await typing.Should().ThrowAsync<Microsoft.AspNetCore.SignalR.HubException>();

        await using var client = await Connect(clientId, AppRoles.Client, []);
        await client.Connection.InvokeAsync("JoinConversation", conversationId);
        await client.Connection.InvokeAsync("Typing", conversationId);
        await NotSeenTyping(staff.Typing, conversationId);
    }

    [Fact]
    public async Task FreeClientDisconnect_OfflinePresenceReachesManagerWithoutRight()
    {
        var withoutRight = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        await Seed(clientId);
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(withoutRight, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Ok([]));
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<ClientBookingSnapshot>.Ok([]));

        await using var staff = await Connect(withoutRight, AppRoles.Manager, []);
        var client = await Connect(clientId, AppRoles.Client, []);
        await WaitPresence(staff.Presence, clientId, online: true);
        await client.DisposeAsync();
        await WaitPresence(staff.Presence, clientId, online: false);
    }

    [Fact]
    public async Task ForeignClientPresence_DoesNotReachManagerWithoutRight()
    {
        var assigned = Guid.NewGuid();
        var withoutRight = Guid.NewGuid();
        var withRight = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        await Seed(clientId);
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(withoutRight, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Ok([]));
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<ClientBookingSnapshot>.Ok(
            [
                new ClientBookingSnapshot(Guid.NewGuid(), clientId, "InProgress", assigned, BookingAt)
            ]));
        StubManager(assigned);
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUsersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                IdentityUsersLookup.Ok(ids.Select(id =>
                    new IdentityUserLookup(IdentityLookupStatus.Found, id, "Менеджер", AppRoles.Manager)).ToList()));

        await using var hidden = await Connect(withoutRight, AppRoles.Manager, []);
        await using var open = await Connect(withRight, AppRoles.Manager, [ManagerRights.OthersClients]);
        await using var client = await Connect(clientId, AppRoles.Client, []);

        await WaitPresence(open.Presence, clientId, online: true);
        await NotSeenPresence(hidden.Presence, clientId);
    }

    private async Task<Guid> Seed(Guid clientId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IChatMessageRepository>();
        var message = await repository.AppendAsync(new AppendChatMessage(
            clientId, "Клиент", clientId.ToString(), "Клиент", SenderRole.Client, "seed"));
        return message.ConversationId;
    }

    private void SetUser(Guid userId, string role, IReadOnlyList<string> rights)
    {
        var user = _fixture.Factory.CurrentUserServiceMock;
        user.Setup(x => x.UserId).Returns(userId);
        user.Setup(x => x.Role).Returns(role);
        user.Setup(x => x.IsAuthenticated).Returns(true);
        user.Setup(x => x.Rights).Returns(rights);
        user.Setup(x => x.DisplayName).Returns("Тест");
    }

    private HttpClient Http(Guid userId, string role, IReadOnlyList<string> rights)
    {
        var http = _fixture.CreateClient();
        http.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer",
                JwtTokenHelper.GenerateToken(userId, role, rights));
        return http;
    }

    private async Task<Live> Connect(Guid userId, string role, IReadOnlyList<string> rights)
    {
        var token = JwtTokenHelper.GenerateToken(userId, role, rights);
        var baseAddress = _fixture.Factory.Server.BaseAddress ?? new Uri("http://localhost");
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(baseAddress, "hubs/chat"), options =>
            {
                options.HttpMessageHandlerFactory = _ => _fixture.Factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();
        var live = new Live(connection);
        connection.On<Guid, ConversationMessageDto>("MessageCreated", (_, message) => live.Messages.Enqueue(message));
        connection.On<string, bool, DateTime?>("Presence", (subject, online, _) =>
            live.Presence.Enqueue((subject, online)));
        connection.On<Guid, string, string>("Typing", (id, _, _) => live.Typing.Enqueue(id));
        await connection.StartAsync();
        // StartAsync завершается после handshake. OnConnectedAsync ещё может не записать
        // сотрудника в реестр, и Presence клиента уйдёт мимо этого соединения.
        await connection.InvokeAsync("LeaveConversation", Guid.Empty);
        return live;
    }

    private void StubManager(Guid managerId) => StubIdentity(managerId, "Менеджер", AppRoles.Manager);

    private void StubIdentity(Guid userId, string name, string role)
    {
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdentityUserLookup(IdentityLookupStatus.Found, userId, name, role));
    }

    private static async Task Wait(ConcurrentQueue<ConversationMessageDto> queue, Func<ConversationMessageDto, bool> match)
    {
        var start = Stopwatch.StartNew();
        while (start.Elapsed < WaitLimit)
        {
            if (queue.ToArray().Any(match))
                return;
            await Task.Delay(20);
        }

        throw new TimeoutException("Событие не пришло.");
    }

    private static async Task NotSeen(ConcurrentQueue<ConversationMessageDto> queue, Func<ConversationMessageDto, bool> match)
    {
        var start = Stopwatch.StartNew();
        while (start.Elapsed < Quiet)
        {
            queue.ToArray().Should().NotContain(item => match(item));
            await Task.Delay(20);
        }
    }

    private static async Task WaitPresence(ConcurrentQueue<(string Subject, bool Online)> queue, Guid clientId, bool online)
    {
        var start = Stopwatch.StartNew();
        while (start.Elapsed < WaitLimit)
        {
            if (queue.ToArray().Any(item => item.Subject == clientId.ToString() && item.Online == online))
                return;
            await Task.Delay(20);
        }

        throw new TimeoutException("Присутствие не пришло.");
    }

    private static async Task NotSeenPresence(ConcurrentQueue<(string Subject, bool Online)> queue, Guid clientId)
    {
        var start = Stopwatch.StartNew();
        while (start.Elapsed < Quiet)
        {
            queue.ToArray().Should().NotContain(item => item.Subject == clientId.ToString());
            await Task.Delay(20);
        }
    }

    private static async Task NotSeenTyping(ConcurrentQueue<Guid> queue, Guid conversationId)
    {
        var start = Stopwatch.StartNew();
        while (start.Elapsed < Quiet)
        {
            queue.ToArray().Should().NotContain(conversationId);
            await Task.Delay(20);
        }
    }

    private sealed class Live(HubConnection connection) : IAsyncDisposable
    {
        public ConcurrentQueue<ConversationMessageDto> Messages { get; } = new();
        public ConcurrentQueue<(string Subject, bool Online)> Presence { get; } = new();
        public ConcurrentQueue<Guid> Typing { get; } = new();
        public HubConnection Connection => connection;

        public async ValueTask DisposeAsync()
        {
            if (connection.State != HubConnectionState.Disconnected)
                await connection.StopAsync();
            await connection.DisposeAsync();
        }
    }
}
