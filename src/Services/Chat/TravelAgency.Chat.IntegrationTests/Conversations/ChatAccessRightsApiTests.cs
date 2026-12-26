using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Chat.Infrastructure.Persistence;
using TravelAgency.Chat.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Conversations;

[Collection("Chat API")]
public sealed class ChatAccessRightsApiTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTime BookingAt = new(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
    private const string ForbiddenText = "Нет доступа к этому чату.";

    private readonly ChatApiFixture _fixture;
    private readonly Dictionary<Guid, ClientBookingSnapshot[]> _bookings = new();
    private readonly Dictionary<Guid, IdentityUserLookup> _users = new();

    public ChatAccessRightsApiTests(ChatApiFixture fixture) => _fixture = fixture;

    public Task InitializeAsync()
    {
        Restore();
        return ClearAsync();
    }

    public Task DisposeAsync()
    {
        _fixture.Factory.IdentityGrpcClientMock.Reset();
        _fixture.Factory.BookingGrpcClientMock.Reset();
        Restore();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Tk02_And_Tk03_ManagerWithoutRight_KeepsOwnAndFreeAndQueueChats()
    {
        var managerA = Guid.NewGuid();
        var ownClient = Guid.NewGuid();
        var freeClient = Guid.NewGuid();
        var queueClient = Guid.NewGuid();
        var ownChat = await Seed(ownClient, "свой");
        var freeChat = await Seed(freeClient, "свободный");
        var queueChat = await Seed(queueClient, "очередь");
        StubMine(managerA, [ownClient]);
        StubBookings(ownClient, Assigned(ownClient, managerA, "InProgress"));
        StubBookings(freeClient);
        StubBookings(queueClient, Assigned(queueClient, null, "New"));
        StubManager(managerA);

        await AssertFullAccess(managerA, AppRoles.Manager, [], ownClient, ownChat, "tk02");
        await AssertFullAccess(managerA, AppRoles.Manager, [], freeClient, freeChat, "tk03a");
        await AssertFullAccess(managerA, AppRoles.Manager, [], queueClient, queueChat, "tk03b");
    }

    [Fact]
    public async Task Tk04_ManagerWithoutRight_ForeignChat_IsForbiddenAndUnchanged()
    {
        var managerA = Guid.NewGuid();
        var managerB = Guid.NewGuid();
        var foreignClient = Guid.NewGuid();
        var chatId = await Seed(foreignClient, "чужой");
        StubMine(managerA, []);
        StubBookings(foreignClient, Assigned(foreignClient, managerB, "InProgress"));
        StubManager(managerA);
        StubManager(managerB);
        var before = await Load(foreignClient);

        SetUser(managerA, AppRoles.Manager, []);
        using var http = Client(managerA, AppRoles.Manager, []);
        await AssertForbidden(http, chatId, foreignClient);

        await using var hub = await Connect(managerA, AppRoles.Manager, []);
        var join = async () => await hub.InvokeAsync("JoinConversation", chatId);
        var hubError = await join.Should().ThrowAsync<HubException>();
        hubError.Which.Message.Should().Contain(ForbiddenText);

        var after = await Load(foreignClient);
        after.LastSeq.Should().Be(before.LastSeq);
        after.AgencyReadSeq.Should().Be(before.AgencyReadSeq);
        (await CountMessages(chatId)).Should().Be(1);
    }

    [Fact]
    public async Task Tk05_And_Tk06_OthersClientsAndAdmin_OpenForeignChat()
    {
        var managerA = Guid.NewGuid();
        var managerB = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var foreignClient = Guid.NewGuid();
        var chatId = await Seed(foreignClient, "чужой");
        StubMine(managerB, []);
        StubMine(adminId, []);
        StubBookings(foreignClient, Assigned(foreignClient, managerA, "Closed"));
        StubManager(managerA);
        StubManager(managerB);

        await AssertFullAccess(managerB, AppRoles.Manager, [ManagerRights.OthersClients], foreignClient, chatId, "tk05");
        await AssertFullAccess(adminId, AppRoles.Admin, ManagerRights.All, foreignClient, chatId, "tk06");
    }

    [Fact]
    public async Task Tk07_Client_OwnChatWorks_ForeignChatForbidden()
    {
        var clientA = Guid.NewGuid();
        var clientB = Guid.NewGuid();
        var own = await Seed(clientA, "свой");
        var foreign = await Seed(clientB, "чужой");
        StubIdentity(clientA, "Клиент А", AppRoles.Client, blocked: false);

        SetUser(clientA, AppRoles.Client, []);
        using var http = Client(clientA, AppRoles.Client, []);
        (await http.GetAsync("/chat/conversations/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await http.GetAsync($"/chat/conversations/{own}/messages")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await http.PostAsJsonAsync("/chat/conversations/me/messages", Body("tk07", "ответ"))).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await http.PostAsJsonAsync($"/chat/conversations/{own}/read", new MarkConversationReadBody(1))).StatusCode
            .Should().Be(HttpStatusCode.OK);

        (await http.GetAsync($"/chat/conversations/{foreign}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await using var hub = await Connect(clientA, AppRoles.Client, []);
        var join = async () => await hub.InvokeAsync("JoinConversation", foreign);
        await join.Should().ThrowAsync<HubException>();
    }

    [Fact]
    public async Task Tk08_AllTabWithoutRight_ListsOnlyFreeClients()
    {
        var managerA = Guid.NewGuid();
        var ownClient = Guid.NewGuid();
        var freeClient = Guid.NewGuid();
        var foreignClient = Guid.NewGuid();
        var other = Guid.NewGuid();
        await Seed(ownClient, "свой");
        await Seed(freeClient, "свободный");
        await Seed(foreignClient, "чужой");
        StubMine(managerA, [ownClient]);
        StubBookings(ownClient, Assigned(ownClient, managerA, "InProgress"));
        StubBookings(freeClient);
        StubBookings(foreignClient, Assigned(foreignClient, other, "Confirmed"));
        StubManager(managerA);
        StubManager(other);

        var all = await List(managerA, "all", []);
        all.Items.Select(item => item.ClientId).Should().Equal(freeClient);
        var mine = await List(managerA, "mine", []);
        mine.Items.Select(item => item.ClientId).Should().Equal(ownClient);
    }

    [Fact]
    public async Task Tk09_AllTabWithRightAndAdmin_ListsEveryChat()
    {
        var managerA = Guid.NewGuid();
        var managerB = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var ownClient = Guid.NewGuid();
        var freeClient = Guid.NewGuid();
        var foreignClient = Guid.NewGuid();
        await Seed(ownClient, "свой");
        await Seed(freeClient, "свободный");
        await Seed(foreignClient, "чужой");
        StubMine(managerB, []);
        StubMine(adminId, []);
        StubBookings(ownClient, Assigned(ownClient, managerA, "InProgress"));
        StubBookings(freeClient);
        StubBookings(foreignClient, Assigned(foreignClient, managerA, "InProgress"));
        StubManager(managerA);

        var withRight = await List(managerB, "all", [ManagerRights.OthersClients]);
        withRight.Items.Select(item => item.ClientId).Should().BeEquivalentTo([ownClient, freeClient, foreignClient]);
        var admin = await List(adminId, "all", ManagerRights.All, AppRoles.Admin);
        admin.Items.Select(item => item.ClientId).Should().BeEquivalentTo([ownClient, freeClient, foreignClient]);
    }

    [Fact]
    public async Task Tk10_AllTabSearchWithoutRight_ReturnsOnlyAccessibleChat()
    {
        var managerA = Guid.NewGuid();
        var freeClient = Guid.NewGuid();
        var foreignClient = Guid.NewGuid();
        var other = Guid.NewGuid();
        await Seed(freeClient, "совпадение-свободно");
        await Seed(foreignClient, "совпадение-чужой");
        StubMine(managerA, []);
        StubBookings(freeClient);
        StubBookings(foreignClient, Assigned(foreignClient, other, "InProgress"));
        StubManager(other);

        SetUser(managerA, AppRoles.Manager, []);
        using var http = Client(managerA, AppRoles.Manager, []);
        var page = await http.GetFromJsonAsync<ConversationListDto>(
            "/chat/conversations?tab=all&q=" + Uri.EscapeDataString("совпадение") + "&limit=100",
            Json);
        page!.Items.Select(item => item.ClientId).Should().Equal(freeClient);
    }

    [Fact]
    public async Task Tk11_AllTabPagingWithoutRight_FillsPagesWithAccessibleChats()
    {
        var managerA = Guid.NewGuid();
        var other = Guid.NewGuid();
        StubMine(managerA, []);
        StubManager(other);
        var free = new List<Guid>();
        for (var index = 0; index < 3; index++)
        {
            var clientId = Guid.NewGuid();
            free.Add(clientId);
            await Seed(clientId, "свободно-" + index);
            StubBookings(clientId);
        }

        for (var index = 0; index < 4; index++)
        {
            var clientId = Guid.NewGuid();
            await Seed(clientId, "чужой-" + index);
            StubBookings(clientId, Assigned(clientId, other, "InProgress"));
        }

        var seen = new List<Guid>();
        string? cursor = null;
        for (var page = 0; page < 5; page++)
        {
            var list = await List(managerA, "all", [], limit: 2, cursor: cursor);
            list.Items.Should().NotContain(item => !free.Contains(item.ClientId));
            seen.AddRange(list.Items.Select(item => item.ClientId));
            cursor = list.NextCursor;
            if (cursor is null)
                break;
        }

        seen.Should().BeEquivalentTo(free);
        seen.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task AllTabAndUnread_With101Chats_StayWithinBookingBatchLimit()
    {
        var managerA = Guid.NewGuid();
        StubMine(managerA, []);
        var free = new List<Guid>();
        for (var index = 0; index < 101; index++)
        {
            var clientId = Guid.NewGuid();
            free.Add(clientId);
            await Seed(clientId, "свободно");
            StubBookings(clientId);
        }

        var seen = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await List(managerA, "all", [], limit: 100, cursor: cursor);
            seen.AddRange(page.Items.Select(item => item.ClientId));
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        seen.Should().BeEquivalentTo(free);
        var unread = await Unread(managerA, AppRoles.Manager, []);
        unread.All.Should().Be(101);
        unread.Total.Should().Be(101);
    }

    [Fact]
    public async Task Tk12_UnreadWithoutRight_CountsOnlyMineAndFree()
    {
        var managerA = Guid.NewGuid();
        var managerB = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var ownClient = Guid.NewGuid();
        var freeClient = Guid.NewGuid();
        var foreignClient = Guid.NewGuid();
        await Seed(ownClient, "а");
        await Seed(ownClient, "б");
        await Seed(freeClient, "в");
        await Seed(foreignClient, "г");
        await Seed(foreignClient, "д");
        StubMine(managerA, [ownClient]);
        StubMine(managerB, []);
        StubMine(adminId, []);
        StubBookings(ownClient, Assigned(ownClient, managerA, "InProgress"));
        StubBookings(freeClient);
        StubBookings(foreignClient, Assigned(foreignClient, managerA, "InProgress"));
        StubManager(managerA);

        var without = await Unread(managerA, AppRoles.Manager, []);
        without.Mine.Should().Be(2);
        without.All.Should().Be(1);
        without.Total.Should().Be(3);

        var withRight = await Unread(managerB, AppRoles.Manager, [ManagerRights.OthersClients]);
        withRight.Mine.Should().Be(0);
        withRight.All.Should().Be(5);
        withRight.Total.Should().Be(5);

        var admin = await Unread(adminId, AppRoles.Admin, ManagerRights.All);
        admin.All.Should().Be(5);
        admin.Total.Should().Be(5);
    }

    [Fact]
    public async Task Tk13_ClosedBookingOfInactiveManager_LeavesClientFree()
    {
        var managerA = Guid.NewGuid();
        var gone = Guid.NewGuid();
        var blocked = Guid.NewGuid();
        var active = Guid.NewGuid();
        var freeGone = Guid.NewGuid();
        var freeBlocked = Guid.NewGuid();
        var foreign = Guid.NewGuid();
        var goneChat = await Seed(freeGone, "ушёл");
        var blockedChat = await Seed(freeBlocked, "блок");
        var foreignChat = await Seed(foreign, "живой");
        StubMine(managerA, []);
        StubBookings(freeGone, Assigned(freeGone, gone, "Closed"));
        StubBookings(freeBlocked, Assigned(freeBlocked, blocked, "Cancelled"));
        StubBookings(foreign, Assigned(foreign, active, "Closed"));
        StubIdentity(gone, "Бывший", AppRoles.Client, blocked: false);
        StubIdentity(blocked, "Блок", AppRoles.Manager, blocked: true);
        StubManager(active);

        await AssertFullAccess(managerA, AppRoles.Manager, [], freeGone, goneChat, "tk13a");
        await AssertFullAccess(managerA, AppRoles.Manager, [], freeBlocked, blockedChat, "tk13b");
        var all = await List(managerA, "all", []);
        all.Items.Select(item => item.ClientId).Should().BeEquivalentTo([freeGone, freeBlocked]);

        SetUser(managerA, AppRoles.Manager, []);
        using var http = Client(managerA, AppRoles.Manager, []);
        (await http.GetAsync($"/chat/conversations/{foreignChat}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Tk14_BookingOrIdentityDown_WithoutRight_Returns503_WithRightKeepsRead()
    {
        var managerA = Guid.NewGuid();
        var managerB = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        var other = Guid.NewGuid();
        var chatId = await Seed(clientId, "живой");
        StubBookings(clientId, Assigned(clientId, other, "InProgress"));
        StubManager(other);
        StubMine(managerA, []);
        StubMine(managerB, []);
        StubMine(adminId, []);

        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(managerA, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Unavailable());
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<ClientBookingSnapshot>.Unavailable());

        SetUser(managerA, AppRoles.Manager, []);
        using (var http = Client(managerA, AppRoles.Manager, []))
        {
            (await http.GetAsync($"/chat/conversations/{chatId}")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            (await http.GetAsync($"/chat/conversations/{chatId}/messages")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            (await http.PostAsJsonAsync($"/chat/conversations/{chatId}/messages", Body("x", "нет"))).StatusCode
                .Should().Be(HttpStatusCode.ServiceUnavailable);
            (await http.GetAsync("/chat/conversations?tab=all")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            (await http.GetAsync("/chat/unread")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        }

        await using (var hub = await Connect(managerA, AppRoles.Manager, []))
        {
            var join = async () => await hub.InvokeAsync("JoinConversation", chatId);
            var error = await join.Should().ThrowAsync<HubException>();
            error.Which.Message.Should().Contain("Сервис заявок недоступен.");
        }

        _fixture.Factory.ApplyConversationClientDefaults();
        StubMine(managerB, []);
        StubMine(adminId, []);
        SetUser(managerB, AppRoles.Manager, [ManagerRights.OthersClients]);
        using (var http = Client(managerB, AppRoles.Manager, [ManagerRights.OthersClients]))
        {
            _fixture.Factory.BookingGrpcClientMock
                .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(RemoteList<ClientBookingSnapshot>.Unavailable());
            (await http.GetAsync($"/chat/conversations/{chatId}")).StatusCode.Should().Be(HttpStatusCode.OK);
            (await http.GetAsync("/chat/conversations?tab=all&limit=100")).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        SetUser(adminId, AppRoles.Admin, ManagerRights.All);
        using (var http = Client(adminId, AppRoles.Admin, ManagerRights.All))
        {
            (await http.GetAsync($"/chat/conversations/{chatId}")).StatusCode.Should().Be(HttpStatusCode.OK);
            (await http.GetAsync("/chat/conversations?tab=all&limit=100")).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        _fixture.Factory.ApplyConversationClientDefaults();
        WireLookups();
        StubMine(managerA, []);
        StubBookings(clientId, Assigned(clientId, other, "InProgress"));
        StubManager(other);
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUsersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(IdentityUsersLookup.Unavailable());
        SetUser(managerA, AppRoles.Manager, []);
        using var down = Client(managerA, AppRoles.Manager, []);
        (await down.GetAsync($"/chat/conversations/{chatId}")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var problem = await down.GetAsync($"/chat/conversations/{chatId}");
        JsonDocument.Parse(await problem.Content.ReadAsStringAsync())
            .RootElement.GetProperty("detail").GetString()
            .Should().Be("Сервис профилей недоступен.");
    }

    private async Task AssertFullAccess(
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        Guid clientId,
        Guid chatId,
        string prefix)
    {
        StubIdentity(userId, "Сотрудник", role, blocked: false);
        StubIdentity(clientId, "Клиент", AppRoles.Client, blocked: false);
        SetUser(userId, role, rights);
        using var http = Client(userId, role, rights);
        (await http.GetAsync($"/chat/conversations/{chatId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await http.GetAsync($"/chat/conversations/{chatId}/messages")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await http.GetAsync($"/chat/conversations/{chatId}/search?q=" + Uri.EscapeDataString("свой"))).StatusCode
            .Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.BadRequest);
        (await http.GetAsync($"/chat/clients/{clientId}/conversation")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await http.PostAsJsonAsync($"/chat/conversations/{chatId}/messages", Body(prefix + "-id", "ответ"))).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await http.PostAsJsonAsync($"/chat/clients/{clientId}/messages", Body(prefix + "-client", "ещё"))).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await http.PostAsJsonAsync($"/chat/conversations/{chatId}/read", new MarkConversationReadBody(1))).StatusCode
            .Should().Be(HttpStatusCode.OK);

        await using var hub = await Connect(userId, role, rights);
        await hub.InvokeAsync("JoinConversation", chatId);
    }

    private static async Task AssertForbidden(HttpClient http, Guid chatId, Guid clientId)
    {
        foreach (var response in new[]
        {
            await http.GetAsync($"/chat/conversations/{chatId}"),
            await http.GetAsync($"/chat/conversations/{chatId}/messages"),
            await http.GetAsync($"/chat/conversations/{chatId}/search?q=текст"),
            await http.GetAsync($"/chat/clients/{clientId}/conversation"),
            await http.PostAsJsonAsync($"/chat/conversations/{chatId}/messages", Body("no-id", "нет")),
            await http.PostAsJsonAsync($"/chat/clients/{clientId}/messages", Body("no-client", "нет")),
            await http.PostAsJsonAsync($"/chat/conversations/{chatId}/read", new MarkConversationReadBody(1))
        })
        {
            var body = await response.Content.ReadAsStringAsync();
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, body);
            body.Should().Contain("detail");
            JsonDocument.Parse(body).RootElement.GetProperty("detail").GetString().Should().Be(ForbiddenText);
        }
    }

    private async Task<ConversationListDto> List(
        Guid userId,
        string tab,
        IReadOnlyList<string> rights,
        string role = AppRoles.Manager,
        int limit = 100,
        string? cursor = null)
    {
        SetUser(userId, role, rights);
        using var http = Client(userId, role, rights);
        var path = $"/chat/conversations?tab={tab}&limit={limit}";
        if (!string.IsNullOrEmpty(cursor))
            path += "&cursor=" + Uri.EscapeDataString(cursor);
        var response = await http.GetAsync(path);
        var payload = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, payload);
        return JsonSerializer.Deserialize<ConversationListDto>(payload, Json)!;
    }

    private async Task<StaffUnreadDto> Unread(Guid userId, string role, IReadOnlyList<string> rights)
    {
        SetUser(userId, role, rights);
        using var http = Client(userId, role, rights);
        var response = await http.GetAsync("/chat/unread");
        var payload = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, payload);
        return JsonSerializer.Deserialize<StaffUnreadDto>(payload, Json)!;
    }

    private async Task<Guid> Seed(Guid clientId, string text)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IChatMessageRepository>();
        var message = await repository.AppendAsync(new AppendChatMessage(
            clientId, "Клиент", clientId.ToString(), "Клиент", SenderRole.Client, text));
        return message.ConversationId;
    }

    private async Task<TravelAgency.Chat.Domain.Entities.ChatConversation> Load(Guid clientId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Conversations.AsNoTracking().SingleAsync(item => item.ClientId == clientId);
    }

    private async Task<int> CountMessages(Guid conversationId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Messages.CountAsync(message => message.ConversationId == conversationId);
    }

    private async Task ClearAsync()
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM chat_messages");
        await db.Database.ExecuteSqlRawAsync("DELETE FROM chat_conversations");
    }

    private void Restore()
    {
        _bookings.Clear();
        _users.Clear();
        _fixture.Factory.ApplyConversationClientDefaults();
        WireLookups();
        SetUser(ChatApiApplicationFactory.TestUserId, AppRoles.Client, []);
    }

    private void WireLookups()
    {
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                ids.Count > 100
                    ? RemoteList<ClientBookingSnapshot>.Unavailable()
                    : RemoteList<ClientBookingSnapshot>.Ok(
                        ids.SelectMany(id => _bookings.GetValueOrDefault(id) ?? []).ToList()));
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUsersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                IdentityUsersLookup.Ok(ids.Where(_users.ContainsKey).Select(id => _users[id]).ToList()));
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) =>
                _users.GetValueOrDefault(id) ?? IdentityUserLookup.NotFound(id));
    }

    private void SetUser(Guid userId, string role, IReadOnlyList<string> rights)
    {
        var user = _fixture.Factory.CurrentUserServiceMock;
        user.Setup(x => x.UserId).Returns(userId);
        user.Setup(x => x.Role).Returns(role);
        user.Setup(x => x.DisplayName).Returns("Тест");
        user.Setup(x => x.IsAuthenticated).Returns(true);
        user.Setup(x => x.Rights).Returns(rights);
    }

    private HttpClient Client(Guid userId, string role, IReadOnlyList<string> rights)
    {
        var http = _fixture.CreateClient();
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(userId, role, rights));
        return http;
    }

    private async Task<HubConnection> Connect(Guid userId, string role, IReadOnlyList<string> rights)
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
        await connection.StartAsync();
        return connection;
    }

    private void StubMine(Guid managerId, IReadOnlyList<Guid> clientIds) =>
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(managerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Ok(clientIds));

    private void StubBookings(Guid clientId, params ClientBookingSnapshot[] bookings) =>
        _bookings[clientId] = bookings;

    private void StubManager(Guid managerId) =>
        StubIdentity(managerId, "Менеджер", AppRoles.Manager, blocked: false);

    private void StubIdentity(Guid userId, string name, string role, bool blocked) =>
        _users[userId] = new IdentityUserLookup(IdentityLookupStatus.Found, userId, name, role, blocked);

    private static ClientBookingSnapshot Assigned(Guid clientId, Guid? managerId, string status) =>
        new(Guid.NewGuid(), clientId, status, managerId, BookingAt);

    private static SendConversationMessageBody Body(string clientMessageId, string text) =>
        new(clientMessageId, text, null);
}
