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
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Chat.Infrastructure.Persistence;
using TravelAgency.Chat.IntegrationTests.Grpc;
using TravelAgency.Chat.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Conversations;

[Collection("Chat API")]
public class NamesFromIdentityTests : IAsyncLifetime
{
    private const string ClientEmail = "anna.petrova@example.com";
    private const string ManagerEmail = "igor.sidorov@example.com";
    private const string ClientName = "Анна Петрова";
    private const string ManagerName = "Игорь Сидоров";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTime BookingAt = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly ChatApiFixture _fixture;

    public NamesFromIdentityTests(ChatApiFixture fixture) => _fixture = fixture;

    public Task InitializeAsync()
    {
        Restore();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        Restore();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Tk5_ClientStartsChat_StoresIdentityNameNotEmail()
    {
        var clientId = Guid.NewGuid();
        StubIdentity(clientId, ClientName, AppRoles.Client);
        SetUser(clientId, AppRoles.Client, ClientEmail);

        using var http = Client(clientId, AppRoles.Client);
        var response = await http.PostAsJsonAsync("/chat/conversations/me/messages", Body("tk5", "здравствуйте"));
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        var sent = JsonSerializer.Deserialize<ConversationMessageDto>(body, Json);

        sent!.SenderName.Should().Be(ClientName);
        body.Should().NotContain(ClientEmail);
        var stored = await LoadConversation(clientId);
        stored.ClientName.Should().Be(ClientName);
        stored.LastSeq.Should().Be(1);
        (await SenderName(sent.Id)).Should().Be(ClientName);
        await NamesDoNotContainEmail(clientId, ClientEmail);
    }

    [Fact]
    public async Task Tk6_ManagerStartsChat_StoresBothIdentityNames()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        StubIdentity(clientId, ClientName, AppRoles.Client);
        StubIdentity(managerId, ManagerName, AppRoles.Manager);
        SetUser(managerId, AppRoles.Manager, ManagerEmail);

        using var http = Client(managerId, AppRoles.Manager);
        var response = await http.PostAsJsonAsync($"/chat/clients/{clientId}/messages", Body("tk6", "добрый день"));
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        var sent = JsonSerializer.Deserialize<ConversationMessageDto>(body, Json);

        sent!.SenderName.Should().Be(ManagerName);
        (await LoadConversation(clientId)).ClientName.Should().Be(ClientName);
        (await SenderName(sent.Id)).Should().Be(ManagerName);
        body.Should().NotContain(ClientEmail);
        body.Should().NotContain(ManagerEmail);
        await NamesDoNotContainEmail(clientId, ClientEmail);
        await NamesDoNotContainEmail(clientId, ManagerEmail);
    }

    [Fact]
    public async Task Tk7_StaffReply_UsesIdentityAuthorAndKeepsSnapshot()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await Append(new AppendChatMessage(clientId, "Сохранённое", managerId.ToString(), "Архив", SenderRole.Manager, "раньше", ClientMessageId: "old"));
        StubIdentity(managerId, ManagerName, AppRoles.Manager);
        SetUser(managerId, AppRoles.Manager, ManagerEmail);

        var conversation = await LoadConversation(clientId);
        using var http = Client(managerId, AppRoles.Manager);
        var response = await http.PostAsJsonAsync(
            $"/chat/conversations/{conversation.Id}/messages",
            Body("tk7", "ответ"));
        var sent = await ReadOk<ConversationMessageDto>(response);

        sent.SenderName.Should().Be(ManagerName);
        (await LoadConversation(clientId)).ClientName.Should().Be("Сохранённое");
        (await SenderName(sent.Id)).Should().Be(ManagerName);
        (await SenderName(sent.Id)).Should().NotBe(ManagerEmail);
    }

    [Fact]
    public async Task Tk8_EmptySnapshot_IsFilledOnceAndThenKept()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await Append(new AppendChatMessage(clientId, "", managerId.ToString(), "Архив", SenderRole.Manager, "до фичи", ClientMessageId: "old"));
        StubIdentity(clientId, ClientName, AppRoles.Client);
        SetUser(clientId, AppRoles.Client, ClientEmail);

        using var http = Client(clientId, AppRoles.Client);
        (await ReadOk<ConversationMessageDto>(
            await http.PostAsJsonAsync("/chat/conversations/me/messages", Body("tk8-a", "я")))).SenderName.Should().Be(ClientName);
        (await LoadConversation(clientId)).ClientName.Should().Be(ClientName);

        StubIdentity(clientId, "Другое Имя", AppRoles.Client);
        await ReadOk<ConversationMessageDto>(
            await http.PostAsJsonAsync("/chat/conversations/me/messages", Body("tk8-b", "ещё")));

        (await LoadConversation(clientId)).ClientName.Should().Be(ClientName);
        var list = await List(managerId);
        list.Items.Should().Contain(item => item.ClientId == clientId && item.ClientName == ClientName);
    }

    [Fact]
    public async Task Tk9_LegacyHubSend_StoresIdentityNamesNotEmail()
    {
        var clientId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        StubIdentity(clientId, ClientName, AppRoles.Client);
        StubBookingClient(bookingId, clientId);
        SetUser(clientId, AppRoles.Client, ClientEmail);

        try
        {
            await using var connection = Hub(JwtTokenHelper.GenerateToken(clientId, AppRoles.Client));
            await connection.StartAsync();
            await connection.InvokeAsync("SendMessage", bookingId, "из хаба", (IReadOnlyList<string>?)null);
        }
        finally
        {
            Restore();
        }

        var stored = await LoadConversation(clientId);
        stored.ClientName.Should().Be(ClientName);
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        var sender = await db.Messages.AsNoTracking()
            .Where(message => message.ConversationId == stored.Id)
            .Select(message => message.SenderName)
            .SingleAsync();
        sender.Should().Be(ClientName);
        sender.Should().NotBe(ClientEmail);
    }

    [Fact]
    public async Task Tk10_OwnConversationWithoutChat_UsesIdentityName()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        StubIdentity(clientId, ClientName, AppRoles.Client);
        StubIdentity(managerId, ManagerName, AppRoles.Manager);
        StubBookings(clientId, new ClientBookingSnapshot(Guid.Parse("10000000-0000-0000-0000-000000000010"), clientId, "InProgress", managerId, BookingAt));
        SetUser(clientId, AppRoles.Client, ClientEmail);

        using var http = Client(clientId, AppRoles.Client);
        var response = await http.GetAsync("/chat/conversations/me");
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        var details = JsonSerializer.Deserialize<ConversationDetailsDto>(body, Json);

        details!.Exists.Should().BeFalse();
        details.ClientName.Should().Be(ClientName);
        details.Header.Title.Should().Be(ManagerName);
        details.Header.ManagerName.Should().Be(ManagerName);
        body.Should().NotContain(ClientEmail);
    }

    [Fact]
    public async Task Tk11_ListPage_AsksIdentityOnceForClientsAndManagers()
    {
        await ClearAsync();
        var clients = Enumerable.Range(0, 30).Select(_ => Guid.NewGuid()).ToArray();
        var managers = clients.ToDictionary(id => id, _ => Guid.NewGuid());
        foreach (var clientId in clients)
            await Append(new AppendChatMessage(clientId, "", clientId.ToString(), "Архив", SenderRole.Client, "текст", ClientMessageId: "s-" + clientId.ToString("N")[..8]));

        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                RemoteList<ClientBookingSnapshot>.Ok(ids.Select(id =>
                    new ClientBookingSnapshot(Guid.NewGuid(), id, "InProgress", managers[id], BookingAt)).ToList()));

        var calls = 0;
        IReadOnlyCollection<Guid>? requested = null;
        var singleCalls = 0;
        var identity = _fixture.Factory.IdentityGrpcClientMock;
        identity
            .Setup(x => x.GetUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns((Guid id, CancellationToken _) =>
            {
                singleCalls++;
                return Task.FromResult(IdentityUserLookup.NotFound(id));
            });
        identity
            .Setup(x => x.GetUsersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
            {
                calls++;
                requested = ids.Distinct().ToArray();
                var users = requested.Select(id =>
                {
                    var isClient = managers.ContainsKey(id);
                    var name = isClient ? "Клиент " + id.ToString("N")[..8] : "Менеджер " + id.ToString("N")[..8];
                    var role = isClient ? AppRoles.Client : AppRoles.Manager;
                    return new IdentityUserLookup(IdentityLookupStatus.Found, id, name, role);
                }).ToList();
                return Task.FromResult(IdentityUsersLookup.Ok(users));
            });

        var list = await List(Guid.NewGuid(), limit: 100);

        calls.Should().Be(1);
        singleCalls.Should().Be(0);
        requested.Should().NotBeNull();
        requested!.Should().BeEquivalentTo(clients.Concat(managers.Values));
        var sample = clients[0];
        var row = list.Items.Should().Contain(item => item.ClientId == sample).Which;
        row.ClientName.Should().Be("Клиент " + sample.ToString("N")[..8]);
        row.ManagerId.Should().Be(managers[sample]);
        row.ManagerName.Should().Be("Менеджер " + managers[sample].ToString("N")[..8]);
        (await LoadConversation(sample)).ClientName.Should().Be(row.ClientName);
        await ClearAsync();
    }

    [Fact]
    public async Task Limit100_EmptySnapshotsAndDistinctManagers_FillsNamesFromTwoIdentityCalls()
    {
        await ClearAsync();
        try
        {
            const int pageSize = 100;
            var managers = new Dictionary<Guid, Guid>(pageSize);
            var names = new Dictionary<Guid, string>(pageSize * 2);
            for (var n = 1; n <= pageSize; n++)
            {
                var clientId = IdentityGrpcClientBatchTests.Id(n);
                var managerId = IdentityGrpcClientBatchTests.Id(pageSize + n);
                managers[clientId] = managerId;
                names[clientId] = "Клиент " + n.ToString("D3");
                names[managerId] = "Менеджер " + n.ToString("D3");
                await Append(new AppendChatMessage(
                    clientId,
                    "",
                    clientId.ToString(),
                    "Архив",
                    SenderRole.Client,
                    "текст",
                    ClientMessageId: "batch-" + n.ToString("D3")));
            }

            _fixture.Factory.BookingGrpcClientMock
                .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                    RemoteList<ClientBookingSnapshot>.Ok(ids.Select(id =>
                        new ClientBookingSnapshot(Guid.NewGuid(), id, "InProgress", managers[id], BookingAt)).ToList()));

            await using var identity = await IdentitySummaryDouble.StartAsync(names);
            _fixture.Factory.IdentityGrpcClientMock
                .Setup(x => x.GetUsersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .Returns((IReadOnlyCollection<Guid> ids, CancellationToken ct) => identity.Client.GetUsersAsync(ids, ct));

            var list = await List(IdentityGrpcClientBatchTests.Id(900), limit: 100);

            identity.Calls.Select(call => call.Length).Should().Equal(100, 100);
            identity.Calls.SelectMany(call => call).Should().OnlyHaveUniqueItems();
            identity.CallsOverlapped.Should().BeFalse();
            list.Items.Should().HaveCount(pageSize);
            foreach (var item in list.Items)
            {
                item.ClientName.Should().Be(names[item.ClientId]);
                item.ManagerId.Should().Be(managers[item.ClientId]);
                item.ManagerName.Should().Be(names[managers[item.ClientId]]);
            }

            (await LoadConversation(IdentityGrpcClientBatchTests.Id(1))).ClientName.Should().Be(names[IdentityGrpcClientBatchTests.Id(1)]);
        }
        finally
        {
            await ClearAsync();
        }
    }

    [Fact]
    public async Task Tk12_IdentityDown_ClientSendDoesNotCreateChatOrSeq()
    {
        var clientId = Guid.NewGuid();
        SetUser(clientId, AppRoles.Client, ClientEmail);
        using var http = Client(clientId, AppRoles.Client);

        var response = await http.PostAsJsonAsync("/chat/conversations/me/messages", Body("tk12", "нет сети"));

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        await ConversationMissing(clientId);
    }

    [Fact]
    public async Task Tk13_IdentityDown_ManagerAndHubDoNotCreateChat()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        StubBookingClient(bookingId, clientId);
        SetUser(managerId, AppRoles.Manager, ManagerEmail);

        using (var http = Client(managerId, AppRoles.Manager))
        {
            var response = await http.PostAsJsonAsync($"/chat/clients/{clientId}/messages", Body("tk13", "первым"));
            response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        }

        await ConversationMissing(clientId);

        try
        {
            await using var connection = Hub(JwtTokenHelper.GenerateToken(managerId, AppRoles.Manager));
            await connection.StartAsync();
            var send = async () => await connection.InvokeAsync("SendMessage", bookingId, "из хаба", (IReadOnlyList<string>?)null);
            await send.Should().ThrowAsync<HubException>();
        }
        finally
        {
            Restore();
        }

        await ConversationMissing(clientId);
    }

    [Fact]
    public async Task Tk14_IdentityDown_DoesNotSave_RetryAfterRecoverySavesOne()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await Append(new AppendChatMessage(clientId, ClientName, clientId.ToString(), ClientName, SenderRole.Client, "есть", ClientMessageId: "seed"));
        var conversation = await LoadConversation(clientId);
        var before = await CountMessages(conversation.Id);
        SetUser(managerId, AppRoles.Manager, ManagerEmail);

        using var http = Client(managerId, AppRoles.Manager);
        var failed = await http.PostAsJsonAsync(
            $"/chat/conversations/{conversation.Id}/messages",
            Body("tk14", "не сейчас"));
        failed.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await CountMessages(conversation.Id)).Should().Be(before);

        StubIdentity(managerId, ManagerName, AppRoles.Manager);
        var saved = await ReadOk<ConversationMessageDto>(await http.PostAsJsonAsync(
            $"/chat/conversations/{conversation.Id}/messages",
            Body("tk14", "теперь")));

        saved.ClientMessageId.Should().Be("tk14");
        saved.SenderName.Should().Be(ManagerName);
        (await CountMessages(conversation.Id)).Should().Be(before + 1);
        (await CountByClientMessage(conversation.Id, "tk14")).Should().Be(1);
    }

    [Fact]
    public async Task Tk15_RepeatOfStoredMessage_DoesNotNeedIdentity()
    {
        var clientId = Guid.NewGuid();
        StubIdentity(clientId, ClientName, AppRoles.Client);
        SetUser(clientId, AppRoles.Client, ClientEmail);
        using var http = Client(clientId, AppRoles.Client);
        var saved = await ReadOk<ConversationMessageDto>(
            await http.PostAsJsonAsync("/chat/conversations/me/messages", Body("tk15", "оригинал")));

        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => IdentityUserLookup.Unavailable(id));
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUsersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(IdentityUsersLookup.Unavailable());

        var response = await http.PostAsJsonAsync("/chat/conversations/me/messages", Body("tk15", "другой текст"));
        var again = await ReadOk<ConversationMessageDto>(response);
        again.Id.Should().Be(saved.Id);
        again.Seq.Should().Be(saved.Seq);
        again.Text.Should().Be("оригинал");
        again.SenderName.Should().Be(ClientName);
    }

    [Fact]
    public async Task Tk16_IdentityDown_ReadsStayAvailableWithEmptyLookups()
    {
        await ClearAsync();
        var clientId = Guid.NewGuid();
        var managerOfBooking = Guid.NewGuid();
        var conversationId = (await Append(new AppendChatMessage(
            clientId, "", clientId.ToString(), "Архив", SenderRole.Client, "в ленте", ClientMessageId: "feed"))).ConversationId;
        StubBookings(clientId, new ClientBookingSnapshot(
            Guid.Parse("10000000-0000-0000-0000-000000000016"), clientId, "InProgress", managerOfBooking, BookingAt));

        var managerId = Guid.NewGuid();
        SetUser(managerId, AppRoles.Manager, ManagerEmail);
        using var http = Client(managerId, AppRoles.Manager);

        var listResponse = await http.GetAsync("/chat/conversations?tab=all&limit=100");
        var listBody = await listResponse.Content.ReadAsStringAsync();
        listResponse.StatusCode.Should().Be(HttpStatusCode.OK, listBody);
        var list = JsonSerializer.Deserialize<ConversationListDto>(listBody, Json);
        var row = list!.Items.Should().Contain(item => item.ClientId == clientId).Which;
        row.ClientName.Should().BeEmpty();
        row.ManagerId.Should().Be(managerOfBooking);
        row.ManagerName.Should().BeEmpty();

        var detailsResponse = await http.GetAsync($"/chat/conversations/{conversationId}");
        detailsResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var details = await detailsResponse.Content.ReadFromJsonAsync<ConversationDetailsDto>(Json);
        details!.ClientName.Should().BeEmpty();
        details.Header.ManagerId.Should().Be(managerOfBooking);
        details.Header.ManagerName.Should().BeNull();

        var feedResponse = await http.GetAsync($"/chat/conversations/{conversationId}/messages");
        feedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var feed = await feedResponse.Content.ReadFromJsonAsync<MessagePageDto>(Json);
        feed!.Messages.Should().ContainSingle(message => message.Text == "в ленте" && message.SenderName == "Архив");

        var unreadResponse = await http.GetAsync("/chat/unread");
        unreadResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var unread = await unreadResponse.Content.ReadFromJsonAsync<StaffUnreadDto>(Json);
        unread!.Mine.Should().Be(0);
        unread.All.Should().Be(1);
        unread.Total.Should().Be(1);
        (await LoadConversation(clientId)).ClientName.Should().BeEmpty();
        await ClearAsync();
    }

    [Fact]
    public async Task Tk17_MissingAuthorIs403_EmptyNameUsesFallbackAndLeavesSnapshotEmpty()
    {
        var clientId = Guid.NewGuid();
        SetUser(clientId, AppRoles.Client, ClientEmail);
        using var http = Client(clientId, AppRoles.Client);
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(clientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(IdentityUserLookup.NotFound(clientId));

        var missing = await http.PostAsJsonAsync("/chat/conversations/me/messages", Body("tk17-a", "нет"));
        missing.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await ConversationMissing(clientId);

        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(clientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdentityUserLookup(IdentityLookupStatus.Found, clientId, "   ", AppRoles.Client));

        var saved = await ReadOk<ConversationMessageDto>(
            await http.PostAsJsonAsync("/chat/conversations/me/messages", Body("tk17-b", "пустое имя")));
        saved.SenderName.Should().Be("Пользователь");
        (await LoadConversation(clientId)).ClientName.Should().BeEmpty();
        (await SenderName(saved.Id)).Should().Be("Пользователь");
        (await SenderName(saved.Id)).Should().NotBe(ClientEmail);
    }

    [Fact]
    public async Task Tk18_NonClientOrUnknown_Returns404AndCreatesNothing()
    {
        var managerId = Guid.NewGuid();
        var otherStaff = Guid.NewGuid();
        var unknownId = Guid.NewGuid();
        StubIdentity(managerId, ManagerName, AppRoles.Manager);
        StubIdentity(otherStaff, "Не клиент", AppRoles.Manager);
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(unknownId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(IdentityUserLookup.NotFound(unknownId));
        SetUser(managerId, AppRoles.Manager, ManagerEmail);

        using var http = Client(managerId, AppRoles.Manager);
        (await http.PostAsJsonAsync($"/chat/clients/{otherStaff}/messages", Body("tk18-a", "нет"))).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
        (await http.PostAsJsonAsync($"/chat/clients/{unknownId}/messages", Body("tk18-b", "нет"))).StatusCode
            .Should().Be(HttpStatusCode.NotFound);

        await ConversationMissing(otherStaff);
        await ConversationMissing(unknownId);
    }

    private async Task<ConversationListDto> List(Guid managerId, int limit = 100)
    {
        SetUser(managerId, AppRoles.Manager, "Сотрудник");
        using var http = Client(managerId, AppRoles.Manager);
        var response = await http.GetAsync($"/chat/conversations?tab=all&limit={limit}");
        return await ReadOk<ConversationListDto>(response);
    }

    private static async Task<T> ReadOk<T>(HttpResponseMessage response)
    {
        var payload = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, payload);
        var dto = JsonSerializer.Deserialize<T>(payload, Json);
        dto.Should().NotBeNull(payload);
        return dto!;
    }

    private async Task<ChatMessage> Append(AppendChatMessage draft)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IChatMessageRepository>();
        return await repository.AppendAsync(draft);
    }

    private async Task<ChatConversation> LoadConversation(Guid clientId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Conversations.AsNoTracking().SingleAsync(conversation => conversation.ClientId == clientId);
    }

    private async Task ConversationMissing(Guid clientId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        (await db.Conversations.AnyAsync(conversation => conversation.ClientId == clientId)).Should().BeFalse();
        (await db.Messages.AnyAsync(message => message.SenderId == clientId.ToString())).Should().BeFalse();
    }

    private async Task<int> CountMessages(Guid conversationId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Messages.CountAsync(message => message.ConversationId == conversationId);
    }

    private async Task<int> CountByClientMessage(Guid conversationId, string clientMessageId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Messages.CountAsync(message =>
            message.ConversationId == conversationId && message.ClientMessageId == clientMessageId);
    }

    private async Task<string> SenderName(Guid messageId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Messages.AsNoTracking()
            .Where(message => message.Id == messageId)
            .Select(message => message.SenderName)
            .SingleAsync();
    }

    private async Task NamesDoNotContainEmail(Guid clientId, string email)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        var conversation = await db.Conversations.AsNoTracking().SingleAsync(item => item.ClientId == clientId);
        conversation.ClientName.Should().NotContain(email);
        var senders = await db.Messages.AsNoTracking()
            .Where(message => message.ConversationId == conversation.Id)
            .Select(message => message.SenderName)
            .ToListAsync();
        senders.Should().OnlyContain(name => !name.Contains(email, StringComparison.Ordinal));
    }

    private async Task ClearAsync()
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM chat_messages");
        await db.Database.ExecuteSqlRawAsync("DELETE FROM chat_conversations");
    }

    private HttpClient Client(Guid userId, string role)
    {
        var http = _fixture.CreateClient();
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(userId, role));
        return http;
    }

    private void SetUser(Guid userId, string role, string name)
    {
        var user = _fixture.Factory.CurrentUserServiceMock;
        user.Setup(x => x.UserId).Returns(userId);
        user.Setup(x => x.Role).Returns(role);
        user.Setup(x => x.DisplayName).Returns(name);
        user.Setup(x => x.IsAuthenticated).Returns(true);
    }

    private void Restore()
    {
        SetUser(ChatApiApplicationFactory.TestUserId, AppRoles.Client, "Test User");
        _fixture.Factory.ApplyConversationClientDefaults();
    }

    private void StubIdentity(Guid userId, string name, string role)
    {
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdentityUserLookup(IdentityLookupStatus.Found, userId, name, role));
    }

    private void StubBookings(Guid clientId, params ClientBookingSnapshot[] bookings)
    {
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(clientId)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<ClientBookingSnapshot>.Ok(bookings));
    }

    private void StubBookingClient(Guid bookingId, Guid clientId)
    {
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetBookingClientIdAsync(bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(clientId);
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.CanWriteBookingAsync(bookingId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ValidateBookingAccessAsync(bookingId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    private HubConnection Hub(string accessToken)
    {
        var factory = _fixture.Factory;
        var baseAddress = factory.Server.BaseAddress ?? new Uri("http://localhost");
        return new HubConnectionBuilder()
            .WithUrl(new Uri(baseAddress, "hubs/chat"), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
            })
            .Build();
    }

    private static SendConversationMessageBody Body(string clientMessageId, string text) =>
        new(clientMessageId, text, null);
}
