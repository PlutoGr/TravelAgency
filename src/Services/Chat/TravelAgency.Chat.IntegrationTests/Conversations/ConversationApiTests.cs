using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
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
using TravelAgency.Chat.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Conversations;

[Collection("Chat API")]
public class ConversationApiTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] LegacyResponseFields =
    [
        "id", "bookingId", "senderId", "senderName", "senderRole", "text", "attachments", "createdAt"
    ];

    private readonly ChatApiFixture _fixture;

    public ConversationApiTests(ChatApiFixture fixture) => _fixture = fixture;

    public Task InitializeAsync()
    {
        RestoreUser();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        RestoreUser();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Tk02_ClientCannotTouchAnotherClientsChat()
    {
        var clientA = Guid.NewGuid();
        var clientB = Guid.NewGuid();
        var chatB = await SendOwn(clientB, "Клиент Б", "секрет", "b-1");
        var before = await LoadConversation(clientB);

        SetUser(clientA, AppRoles.Client, "Клиент А");
        using var http = Client(clientA, AppRoles.Client);
        var id = chatB.ConversationId;

        (await http.GetAsync($"/chat/conversations/{id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await http.GetAsync($"/chat/conversations/{id}/messages")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await http.PostAsJsonAsync($"/chat/conversations/{id}/messages", Body("a-x", "чужое"))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await http.PostAsJsonAsync($"/chat/conversations/{id}/read", new MarkConversationReadBody(1))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        var after = await LoadConversation(clientB);
        after.LastSeq.Should().Be(before.LastSeq);
        after.ClientReadSeq.Should().Be(before.ClientReadSeq);
        after.AgencyReadSeq.Should().Be(before.AgencyReadSeq);
        (await CountMessages(chatB.ConversationId)).Should().Be(1);
    }

    [Fact]
    public async Task Tk03_ClientCannotListOrAddressAnotherClient()
    {
        var clientId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        SetUser(clientId, AppRoles.Client, "Клиент");
        using var http = Client(clientId, AppRoles.Client);

        (await http.GetAsync("/chat/conversations?tab=all")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await http.GetAsync($"/chat/clients/{otherId}/conversation")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await http.PostAsJsonAsync($"/chat/clients/{otherId}/messages", Body("x", "текст"))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Tk04_NewMethodsWithoutToken_Return401()
    {
        using var http = _fixture.CreateClient();
        http.DefaultRequestHeaders.Authorization = null;
        var id = Guid.NewGuid();
        var calls = new (HttpMethod Method, string Path, HttpContent? Body)[]
        {
            (HttpMethod.Get, "/chat/conversations?tab=all", null),
            (HttpMethod.Get, "/chat/conversations/me", null),
            (HttpMethod.Get, $"/chat/conversations/{id}", null),
            (HttpMethod.Get, $"/chat/clients/{id}/conversation", null),
            (HttpMethod.Get, $"/chat/conversations/{id}/messages", null),
            (HttpMethod.Post, "/chat/conversations/me/messages", AsJson(Body("a", "текст"))),
            (HttpMethod.Post, $"/chat/conversations/{id}/messages", AsJson(Body("a", "текст"))),
            (HttpMethod.Post, $"/chat/clients/{id}/messages", AsJson(Body("a", "текст"))),
            (HttpMethod.Post, $"/chat/conversations/{id}/read", AsJson(new MarkConversationReadBody(1))),
            (HttpMethod.Get, "/chat/unread", null)
        };

        foreach (var call in calls)
        {
            var response = await http.SendAsync(new HttpRequestMessage(call.Method, call.Path) { Content = call.Body });
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, call.Path);
        }
    }

    [Fact]
    public async Task Tk05_ChatWithoutBooking_IsInAllAndInNobodyMine()
    {
        var clientId = Guid.NewGuid();
        var manager1 = Guid.NewGuid();
        var manager2 = Guid.NewGuid();
        await SendOwn(clientId, "К1", "без заявки", "k1");
        StubManagerClients(manager1, []);
        StubManagerClients(manager2, []);

        var all1 = await List(manager1, "all");
        var mine1 = await List(manager1, "mine");
        var all2 = await List(manager2, "all");
        var mine2 = await List(manager2, "mine");

        all1.Items.Should().Contain(item => item.ClientId == clientId);
        all2.Items.Should().Contain(item => item.ClientId == clientId);
        mine1.Items.Should().NotContain(item => item.ClientId == clientId);
        mine2.Items.Should().NotContain(item => item.ClientId == clientId);
    }

    [Fact]
    public async Task Tk06_And_Tk07_MineFollowsCurrentBookingManager()
    {
        var clientId = Guid.NewGuid();
        var manager1 = Guid.NewGuid();
        var manager2 = Guid.NewGuid();
        await SendOwn(clientId, "К1", "заявка", "k1");
        StubManagerClients(manager1, [clientId]);
        StubManagerClients(manager2, []);

        (await List(manager1, "mine")).Items.Should().Contain(item => item.ClientId == clientId);
        (await List(manager1, "all")).Items.Should().Contain(item => item.ClientId == clientId);
        (await List(manager2, "mine")).Items.Should().NotContain(item => item.ClientId == clientId);
        (await List(manager2, "all")).Items.Should().Contain(item => item.ClientId == clientId);

        StubManagerClients(manager1, []);
        StubManagerClients(manager2, [clientId]);

        (await List(manager2, "mine")).Items.Should().Contain(item => item.ClientId == clientId);
        (await List(manager1, "mine")).Items.Should().NotContain(item => item.ClientId == clientId);
    }

    [Fact]
    public async Task Tk08_ClientWithTwoManagers_IsInBothMineTabs()
    {
        var clientId = Guid.NewGuid();
        var manager1 = Guid.NewGuid();
        var manager2 = Guid.NewGuid();
        await SendOwn(clientId, "К1", "две заявки", "k1");
        StubManagerClients(manager1, [clientId]);
        StubManagerClients(manager2, [clientId]);

        (await List(manager1, "mine")).Items.Should().Contain(item => item.ClientId == clientId);
        (await List(manager2, "mine")).Items.Should().Contain(item => item.ClientId == clientId);
    }

    [Fact]
    public async Task Tk09_AdminMine_IsOnlyClientsWithAdminsBooking()
    {
        var client1 = Guid.NewGuid();
        var client2 = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        await SendOwn(client1, "К1", "с заявкой", "a");
        await SendOwn(client2, "К2", "без заявки", "b");
        StubManagerClients(adminId, [client1]);

        var mine = await List(adminId, "mine", role: AppRoles.Admin);
        var all = await List(adminId, "all", role: AppRoles.Admin);

        mine.Items.Select(item => item.ClientId).Should().Equal(client1);
        all.Items.Should().Contain(item => item.ClientId == client1);
        all.Items.Should().Contain(item => item.ClientId == client2);
    }

    [Fact]
    public async Task Tk10_BookingDown_MineAndUnread503_AllKeepsEmptyLabels()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await SendOwn(clientId, "К1", "жив", "k1");
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Unavailable());
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<ClientBookingSnapshot>.Unavailable());

        SetUser(managerId, AppRoles.Manager, "М");
        using var http = Client(managerId, AppRoles.Manager);
        (await http.GetAsync("/chat/conversations?tab=mine")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await http.GetAsync("/chat/unread")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        var all = await http.GetFromJsonAsync<ConversationListDto>("/chat/conversations?tab=all&limit=100", Json);
        var row = all!.Items.Should().Contain(item => item.ClientId == clientId).Which;
        row.ManagerId.Should().BeNull();
        row.ManagerName.Should().BeEmpty();
    }

    [Fact]
    public async Task Tk11_MissingOrUnknownTab_Returns400()
    {
        var managerId = Guid.NewGuid();
        SetUser(managerId, AppRoles.Manager, "М");
        using var http = Client(managerId, AppRoles.Manager);

        (await http.GetAsync("/chat/conversations")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await http.GetAsync("/chat/conversations?tab=other")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk12_ListPages_AreDescendingWithoutGaps()
    {
        await ClearAsync();
        var origin = new DateTimeOffset(2026, 8, 1, 9, 0, 0, TimeSpan.Zero);
        var clock = _fixture.Factory.Clock;
        clock.UtcNow = origin;
        await SendOwn(Guid.NewGuid(), "А", "a", "a");
        clock.UtcNow = origin.AddHours(1);
        await SendOwn(Guid.NewGuid(), "Б", "b", "b");
        clock.UtcNow = origin.AddHours(2);
        await SendOwn(Guid.NewGuid(), "В", "c", "c");
        await SendOwn(Guid.NewGuid(), "Г", "d", "d");
        clock.UtcNow = origin.AddHours(3);
        await SendOwn(Guid.NewGuid(), "Д", "e", "e");

        var expected = await ExpectedListOrderAsync();
        expected.Should().HaveCount(5);

        var managerId = Guid.NewGuid();
        var seen = new List<Guid>();
        string? cursor = null;
        var pages = 0;
        ConversationListDto? lastPage = null;
        do
        {
            var page = await List(managerId, "all", 2, cursor);
            pages++;
            seen.AddRange(page.Items.Select(item => item.Id));
            cursor = page.NextCursor;
            lastPage = page;
        }
        while (cursor is not null && pages < 10);

        seen.Should().Equal(expected);
        lastPage!.NextCursor.Should().BeNull();
        pages.Should().Be(3);
        seen.Distinct().Should().HaveCount(5);
    }

    [Fact]
    public async Task Tk15_MyConversationWithoutChat_ReturnsHeaderOnly()
    {
        var withoutBooking = Guid.NewGuid();
        var withBooking = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        StubBookings(withBooking, ActiveBooking(withBooking, managerId, new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc)));
        StubIdentity(managerId, "Ольга Менеджер", AppRoles.Manager);

        SetUser(withoutBooking, AppRoles.Client, "Без заявки");
        using (var http = Client(withoutBooking, AppRoles.Client))
        {
            var empty = await http.GetFromJsonAsync<ConversationDetailsDto>("/chat/conversations/me", Json);
            empty!.Exists.Should().BeFalse();
            empty.Id.Should().BeNull();
            empty.Header.Title.Should().Be("Турагентство");
            empty.Header.ManagerId.Should().BeNull();
        }

        SetUser(withBooking, AppRoles.Client, "С заявкой");
        using var withHttp = Client(withBooking, AppRoles.Client);
        var headed = await withHttp.GetFromJsonAsync<ConversationDetailsDto>("/chat/conversations/me", Json);
        headed!.Exists.Should().BeFalse();
        headed.Header.Title.Should().Be("Ольга Менеджер");
        headed.Header.ManagerId.Should().Be(managerId);
        headed.Header.ManagerName.Should().Be("Ольга Менеджер");
    }

    [Fact]
    public async Task Tk16_OpenByIdAndByClient_UnknownIs404_EmptyClientHasHeader()
    {
        var client1 = Guid.NewGuid();
        var client2 = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var sent = await SendOwn(client1, "К1", "есть чат", "k1");
        SetUser(client1, AppRoles.Client, "К1");
        using (var asClient = Client(client1, AppRoles.Client))
        {
            (await asClient.PostAsJsonAsync(
                $"/chat/conversations/{sent.ConversationId}/read",
                new MarkConversationReadBody(1))).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        SetUser(managerId, AppRoles.Manager, "М");
        using var http = Client(managerId, AppRoles.Manager);
        (await http.PostAsJsonAsync(
            $"/chat/conversations/{sent.ConversationId}/read",
            new MarkConversationReadBody(1))).StatusCode.Should().Be(HttpStatusCode.OK);

        var byId = await http.GetFromJsonAsync<ConversationDetailsDto>($"/chat/conversations/{sent.ConversationId}", Json);
        var byClient = await http.GetFromJsonAsync<ConversationDetailsDto>($"/chat/clients/{client1}/conversation", Json);
        byId!.Id.Should().Be(sent.ConversationId);
        byClient!.Id.Should().Be(byId.Id);
        byId.Header.Title.Should().Be("Турагентство");
        byClient.Bookings.Should().BeEmpty();
        byId.ClientReadSeq.Should().Be(1);
        byId.AgencyReadSeq.Should().Be(1);
        byClient.ClientReadSeq.Should().Be(byId.ClientReadSeq);
        byClient.AgencyReadSeq.Should().Be(byId.AgencyReadSeq);

        var empty = await http.GetFromJsonAsync<ConversationDetailsDto>($"/chat/clients/{client2}/conversation", Json);
        empty!.Exists.Should().BeFalse();
        empty.Header.Title.Should().Be("Турагентство");

        (await http.GetAsync($"/chat/conversations/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tk17_FirstClientMessage_CreatesChatWithSeqAndName()
    {
        var moment = new DateTimeOffset(2026, 11, 3, 4, 5, 6, TimeSpan.Zero);
        _fixture.Factory.Clock.UtcNow = moment;
        var clientId = Guid.NewGuid();
        var sent = await SendOwn(clientId, "Анна Клиент", "первое", "c-1");

        sent.Seq.Should().Be(1);
        sent.ClientMessageId.Should().Be("c-1");
        sent.Id.Should().NotBe(Guid.Empty);
        sent.CreatedAt.Should().Be(moment.UtcDateTime);

        var stored = await LoadConversation(clientId);
        stored.ClientName.Should().Be("Анна Клиент");
        stored.LastSeq.Should().Be(1);
    }

    [Fact]
    public async Task Tk18_SameClientMessageId_ReturnsStoredMessagePerAuthor()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var first = await SendOwn(clientId, "Автор А", "оригинал", "same");
        var repeat = await SendOwn(clientId, "Автор А", "другой текст", "same");

        repeat.Id.Should().Be(first.Id);
        repeat.Seq.Should().Be(first.Seq);
        repeat.Text.Should().Be("оригинал");
        (await LoadConversation(clientId)).LastSeq.Should().Be(1);
        (await CountMessages(first.ConversationId)).Should().Be(1);

        var second = await SendToConversation(managerId, AppRoles.Manager, "Автор Б", first.ConversationId, "от б", "same");
        second.Id.Should().NotBe(first.Id);
        second.Seq.Should().Be(2);
        (await LoadConversation(clientId)).LastSeq.Should().Be(2);
        (await CountMessages(first.ConversationId)).Should().Be(2);
    }

    [Fact]
    public async Task Tk19_InvalidSend_Returns400AndStoresNothing()
    {
        var clientId = Guid.NewGuid();
        SetUser(clientId, AppRoles.Client, "Клиент");
        using var http = Client(clientId, AppRoles.Client);
        var bodies = new SendConversationMessageBody?[]
        {
            new(null, "текст", null),
            new("", "текст", null),
            new("   ", "текст", null),
            new(new string('x', 101), "текст", null),
            new("ok", "", null),
            new("ok", "   ", null),
            new("ok", new string('y', 10_001), null)
        };

        foreach (var body in bodies)
        {
            var response = await http.PostAsJsonAsync("/chat/conversations/me/messages", body);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        (await db.Conversations.AnyAsync(conversation => conversation.ClientId == clientId)).Should().BeFalse();
    }

    [Fact]
    public async Task Tk20_AnyManagerCanWrite_AndNamesStayInTheFeed()
    {
        var clientId = Guid.NewGuid();
        var manager1 = Guid.NewGuid();
        var manager2 = Guid.NewGuid();
        var created = await SendOwn(clientId, "Клиент", "я", "c");
        await SendToConversation(manager1, AppRoles.Manager, "Менеджер Один", created.ConversationId, "первый", "m1");
        await SendToConversation(manager2, AppRoles.Manager, "Менеджер Два", created.ConversationId, "второй", "m2");

        var asClient = await Messages(clientId, AppRoles.Client, created.ConversationId);
        var asManager = await Messages(manager1, AppRoles.Manager, created.ConversationId);
        asClient.Messages.Select(message => message.SenderName).Should().Equal("Клиент", "Менеджер Один", "Менеджер Два");
        asManager.Messages.Select(message => message.Seq).Should().Equal(1, 2, 3);
        asManager.Messages.Select(message => message.SenderName).Should().Equal("Клиент", "Менеджер Один", "Менеджер Два");
    }

    [Fact]
    public async Task Tk21_ManagerStartsChat_FillsClientNameFromIdentity()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        StubIdentity(clientId, "Мария", AppRoles.Client);

        var sent = await SendToClient(managerId, "Менеджер", clientId, "здравствуйте", "m-1");
        sent.Seq.Should().Be(1);
        (await LoadConversation(clientId)).ClientName.Should().Be("Мария");
    }

    [Fact]
    public async Task Tk22_PostToNonClient_Returns404AndCreatesNothing()
    {
        var managerUser = Guid.NewGuid();
        var unknownId = Guid.NewGuid();
        var writer = Guid.NewGuid();
        StubIdentity(writer, "М", AppRoles.Manager);
        StubIdentity(managerUser, "Не клиент", AppRoles.Manager);
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(unknownId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(IdentityUserLookup.NotFound(unknownId));

        SetUser(writer, AppRoles.Manager, "М");
        using var http = Client(writer, AppRoles.Manager);
        (await http.PostAsJsonAsync($"/chat/clients/{managerUser}/messages", Body("a", "нет"))).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
        (await http.PostAsJsonAsync($"/chat/clients/{unknownId}/messages", Body("b", "нет"))).StatusCode
            .Should().Be(HttpStatusCode.NotFound);

        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        (await db.Conversations.AnyAsync(conversation => conversation.ClientId == managerUser || conversation.ClientId == unknownId))
            .Should().BeFalse();
    }

    [Fact]
    public async Task Tk23_EmptyClientName_IsFilledOnReadUnlessIdentityIsDown()
    {
        var filledClient = Guid.NewGuid();
        var emptyClient = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await Append(new AppendChatMessage(filledClient, "", managerId.ToString(), "М", SenderRole.Manager, "раньше", ClientMessageId: "old-1"));
        await Append(new AppendChatMessage(emptyClient, "", managerId.ToString(), "М", SenderRole.Manager, "тоже", ClientMessageId: "old-2"));
        StubIdentity(filledClient, "Сохранённое имя", AppRoles.Client);
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(emptyClient, It.IsAny<CancellationToken>()))
            .ReturnsAsync(IdentityUserLookup.NotFound(emptyClient));

        var list = await List(managerId, "all", 100);
        list.Items.Should().Contain(item => item.ClientId == filledClient && item.ClientName == "Сохранённое имя");
        list.Items.Should().Contain(item => item.ClientId == emptyClient && item.ClientName == "");

        SetUser(managerId, AppRoles.Manager, "М");
        using var http = Client(managerId, AppRoles.Manager);
        var filled = await LoadConversation(filledClient);
        var shown = await http.GetFromJsonAsync<ConversationDetailsDto>($"/chat/conversations/{filled.Id}", Json);
        shown!.ClientName.Should().Be("Сохранённое имя");
        (await LoadConversation(filledClient)).ClientName.Should().Be("Сохранённое имя");

        var empty = await LoadConversation(emptyClient);
        var emptyShown = await http.GetFromJsonAsync<ConversationDetailsDto>($"/chat/conversations/{empty.Id}", Json);
        emptyShown!.ClientName.Should().BeEmpty();
        (await LoadConversation(emptyClient)).ClientName.Should().BeEmpty();
    }

    [Fact]
    public async Task Tk24_LegacyHubSend_FillsClientNameFromIdentity()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        StubIdentity(clientId, "Иван Клиент", AppRoles.Client);
        StubIdentity(managerId, "Менеджер", AppRoles.Manager);
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetBookingClientIdAsync(bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(clientId);
        SetUser(managerId, AppRoles.Manager, "Менеджер");

        try
        {
            await using var connection = Hub(JwtTokenHelper.GenerateToken(managerId, AppRoles.Manager));
            await connection.StartAsync();
            await connection.InvokeAsync("SendMessage", bookingId, "первым", (IReadOnlyList<string>?)null);
        }
        finally
        {
            RestoreUser();
        }

        (await LoadConversation(clientId)).ClientName.Should().Be("Иван Клиент");
    }

    [Fact]
    public async Task Tk25_BookingMustBelongToTheChatClient()
    {
        var client1 = Guid.NewGuid();
        var client2 = Guid.NewGuid();
        var ownBooking = Guid.NewGuid();
        var foreignBooking = Guid.NewGuid();
        var unknownBooking = Guid.NewGuid();
        StubBookingClient(ownBooking, client1);
        StubBookingClient(foreignBooking, client2);
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetBookingClientAsync(unknownBooking, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BookingClientLink(BookingClientStatus.NotFound, null));

        var created = await SendOwn(client1, "К1", "без заявки", "c0");
        var accepted = await SendToConversation(
            client1, AppRoles.Client, "К1", created.ConversationId, "по своей", "c1", ownBooking);
        accepted.BookingId.Should().Be(ownBooking);

        SetUser(client1, AppRoles.Client, "К1");
        using var http = Client(client1, AppRoles.Client);
        (await http.PostAsJsonAsync(
            $"/chat/conversations/{created.ConversationId}/messages",
            Body("c2", "чужая", foreignBooking))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await http.PostAsJsonAsync(
            $"/chat/conversations/{created.ConversationId}/messages",
            Body("c3", "нет", unknownBooking))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RepeatWithSameClientMessageId_ReturnsStoredMessageWhenBookingIsDown()
    {
        var clientId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        StubBookingClient(bookingId, clientId);
        var created = await SendOwn(clientId, "К1", "без заявки", "c0");
        var saved = await SendToConversation(
            clientId, AppRoles.Client, "К1", created.ConversationId, "по заявке", "c-book", bookingId);

        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetBookingClientAsync(bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BookingClientLink(BookingClientStatus.Unavailable, null));

        SetUser(clientId, AppRoles.Client, "К1");
        using var http = Client(clientId, AppRoles.Client);
        var repeat = await http.PostAsJsonAsync(
            $"/chat/conversations/{created.ConversationId}/messages",
            Body("c-book", "повтор", bookingId));
        var repeatBody = await repeat.Content.ReadAsStringAsync();
        repeat.StatusCode.Should().Be(HttpStatusCode.OK, repeatBody);
        var again = JsonSerializer.Deserialize<ConversationMessageDto>(repeatBody, Json);
        again!.Id.Should().Be(saved.Id);
        again.Seq.Should().Be(saved.Seq);
        again.Text.Should().Be("по заявке");

        var fresh = await http.PostAsJsonAsync(
            $"/chat/conversations/{created.ConversationId}/messages",
            Body("c-new", "ещё", bookingId));
        fresh.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await CountMessages(created.ConversationId)).Should().Be(2);
    }

    [Fact]
    public async Task Tk26_MessageWindow_PagesLimitsAndEdges()
    {
        var clientId = Guid.NewGuid();
        var conversationId = await SeedMessages(clientId, 120);

        var tail = await Messages(clientId, AppRoles.Client, conversationId);
        tail.Messages.Should().HaveCount(50);
        tail.Messages.Select(message => message.Seq).Should().Equal(Enumerable.Range(71, 50).Select(value => (long)value));
        tail.HasMoreBefore.Should().BeTrue();
        tail.HasMoreAfter.Should().BeFalse();

        var older = new List<long>();
        var before = tail.Messages[0].Seq;
        var guard = 0;
        while (guard++ < 10)
        {
            var page = await Messages(clientId, AppRoles.Client, conversationId, $"beforeSeq={before}&limit=50");
            if (page.Messages.Count == 0)
            {
                page.HasMoreBefore.Should().BeFalse();
                page.HasMoreAfter.Should().BeTrue();
                break;
            }

            page.Messages.Select(message => message.Seq).Should().OnlyContain(seq => seq < before);
            older.AddRange(page.Messages.Select(message => message.Seq));
            if (!page.HasMoreBefore)
            {
                page.Messages[0].Seq.Should().Be(1);
                break;
            }

            before = page.Messages[0].Seq;
        }

        var forward = new List<long>();
        long? after = 0;
        guard = 0;
        while (after is not null && guard++ < 10)
        {
            var page = await Messages(clientId, AppRoles.Client, conversationId, $"afterSeq={after}&limit=50");
            if (page.Messages.Count == 0)
            {
                page.HasMoreAfter.Should().BeFalse();
                page.HasMoreBefore.Should().BeTrue();
                after = null;
                break;
            }

            forward.AddRange(page.Messages.Select(message => message.Seq));
            after = page.HasMoreAfter ? page.Messages[^1].Seq : null;
        }

        older.Concat(tail.Messages.Select(message => message.Seq)).OrderBy(seq => seq).Should().Equal(Enumerable.Range(1, 120).Select(value => (long)value));
        forward.Should().Equal(Enumerable.Range(1, 120).Select(value => (long)value));

        var around = await Messages(clientId, AppRoles.Client, conversationId, "aroundSeq=60&limit=50");
        around.Messages.Should().HaveCount(50);
        around.Messages.Should().Contain(message => message.Seq == 60);
        around.HasMoreBefore.Should().BeTrue();
        around.HasMoreAfter.Should().BeTrue();

        var capped = await Messages(clientId, AppRoles.Client, conversationId, "limit=500");
        capped.Messages.Should().HaveCount(100);
        capped.Messages[0].Seq.Should().Be(21);
        capped.Messages[^1].Seq.Should().Be(120);

        var atStart = await Messages(clientId, AppRoles.Client, conversationId, "beforeSeq=1");
        atStart.Messages.Should().BeEmpty();
        atStart.HasMoreBefore.Should().BeFalse();
        atStart.HasMoreAfter.Should().BeTrue();

        var atEnd = await Messages(clientId, AppRoles.Client, conversationId, "afterSeq=120");
        atEnd.Messages.Should().BeEmpty();
        atEnd.HasMoreAfter.Should().BeFalse();
        atEnd.HasMoreBefore.Should().BeTrue();
    }

    [Fact]
    public async Task Tk27_BookingFilter_AndMutuallyExclusiveCursors()
    {
        var clientId = Guid.NewGuid();
        var booking1 = Guid.NewGuid();
        var booking2 = Guid.NewGuid();
        var conversationId = (await Append(new AppendChatMessage(clientId, "К", clientId.ToString(), "К", SenderRole.Client, "з1", booking1))).ConversationId;
        await Append(new AppendChatMessage(clientId, "К", clientId.ToString(), "К", SenderRole.Client, "з2", booking2));
        await Append(new AppendChatMessage(clientId, "К", clientId.ToString(), "К", SenderRole.Client, "без"));

        var byBooking = await Messages(clientId, AppRoles.Client, conversationId, $"bookingId={booking1}");
        byBooking.Messages.Should().ContainSingle(message => message.Text == "з1");

        var without = await Messages(clientId, AppRoles.Client, conversationId, "withoutBooking=true");
        without.Messages.Should().ContainSingle(message => message.Text == "без");

        SetUser(clientId, AppRoles.Client, "К");
        using var http = Client(clientId, AppRoles.Client);
        (await http.GetAsync($"/chat/conversations/{conversationId}/messages?bookingId={booking1}&withoutBooking=true"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await http.GetAsync($"/chat/conversations/{conversationId}/messages?beforeSeq=3&afterSeq=1"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk28_LegacyMessages_AppearInNewFeed_OldShapeUnchanged()
    {
        var clientId = Guid.NewGuid();
        var booking1 = Guid.NewGuid();
        var booking2 = Guid.NewGuid();
        StubBookingOwner(booking1, clientId);
        StubBookingOwner(booking2, clientId);
        StubIdentity(clientId, "Клиент", AppRoles.Client);
        SetUser(clientId, AppRoles.Client, "Клиент");
        try
        {
            await using var connection = Hub(JwtTokenHelper.GenerateToken(clientId, AppRoles.Client));
            await connection.StartAsync();
            await connection.InvokeAsync("SendMessage", booking1, "в первую", (IReadOnlyList<string>?)null);
            await connection.InvokeAsync("SendMessage", booking2, "во вторую", (IReadOnlyList<string>?)null);
        }
        finally
        {
            RestoreUser();
        }

        var stored = await LoadConversation(clientId);
        var feed = await Messages(clientId, AppRoles.Client, stored.Id);
        feed.Messages.Select(message => message.BookingId).Should().Equal(booking1, booking2);

        SetUser(clientId, AppRoles.Client, "Клиент");
        using var http = Client(clientId, AppRoles.Client);
        var legacy = await http.GetAsync($"/chat/booking/{booking1}/messages");
        legacy.StatusCode.Should().Be(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await legacy.Content.ReadAsStringAsync());
        var items = document.RootElement.EnumerateArray().ToList();
        items.Should().ContainSingle();
        items[0].GetProperty("text").GetString().Should().Be("в первую");
        items[0].GetProperty("bookingId").GetGuid().Should().Be(booking1);
        items[0].EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(LegacyResponseFields);
    }

    [Fact]
    public async Task Tk30_ReadCursors_ArePerSideAndSharedForAgency()
    {
        var moment = new DateTimeOffset(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
        _fixture.Factory.Clock.UtcNow = moment;
        var clientId = Guid.NewGuid();
        var manager1 = Guid.NewGuid();
        var manager2 = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var created = await SendOwn(clientId, "Клиент", "раз", "c1");
        await SendToConversation(manager1, AppRoles.Manager, "Автор", created.ConversationId, "два", "m1");
        await SendOwn(clientId, "Клиент", "три", "c2");

        SetUser(clientId, AppRoles.Client, "Клиент");
        using (var http = Client(clientId, AppRoles.Client))
        {
            var read = await Read(http, created.ConversationId, 1);
            read.ClientReadSeq.Should().Be(1);
            read.AgencyReadSeq.Should().Be(0);
        }

        SetUser(manager1, AppRoles.Manager, "Автор");
        using (var http = Client(manager1, AppRoles.Manager))
        {
            var read = await Read(http, created.ConversationId, 2);
            read.AgencyReadSeq.Should().Be(2);
            read.ClientReadSeq.Should().Be(1);
        }

        SetUser(manager2, AppRoles.Manager, "Скрытый читатель");
        using (var http = Client(manager2, AppRoles.Manager))
        {
            var read = await Read(http, created.ConversationId, 1);
            read.AgencyReadSeq.Should().Be(2);
            read.AgencyReadBy.Should().Be(manager1);
        }

        SetUser(adminId, AppRoles.Admin, "Админ");
        using (var http = Client(adminId, AppRoles.Admin))
        {
            var read = await Read(http, created.ConversationId, 3);
            read.ClientReadSeq.Should().Be(1);
            read.AgencyReadSeq.Should().Be(3);
            read.AgencyReadBy.Should().Be(adminId);
        }

        (await LoadConversation(clientId)).AgencyReadAt.Should().Be(moment.UtcDateTime);

        SetUser(clientId, AppRoles.Client, "Клиент");
        using var asClient = Client(clientId, AppRoles.Client);
        var body = await asClient.GetStringAsync($"/chat/conversations/{created.ConversationId}");
        body.Should().NotContain("Скрытый читатель");
        body.Should().NotContain("Админ");
        var details = JsonSerializer.Deserialize<ConversationDetailsDto>(body, Json);
        details!.AgencyReadSeq.Should().Be(3);
        details.ClientReadSeq.Should().Be(1);
        details.AgencyReadBy.Should().BeNull();
    }

    [Fact]
    public async Task Tk31_ParallelAgencyReads_KeepTheHigherCursor()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var first = await Append(new AppendChatMessage(clientId, "К", clientId.ToString(), "К", SenderRole.Client, "1"));
        for (var seq = 2; seq <= 20; seq++)
            await Append(new AppendChatMessage(clientId, "К", clientId.ToString(), "К", SenderRole.Client, seq.ToString()));

        SetUser(managerId, AppRoles.Manager, "М");
        using var left = Client(managerId, AppRoles.Manager);
        using var right = Client(managerId, AppRoles.Manager);
        var path = $"/chat/conversations/{first.ConversationId}/read";
        await Task.WhenAll(
            left.PostAsJsonAsync(path, new MarkConversationReadBody(10)),
            right.PostAsJsonAsync(path, new MarkConversationReadBody(20)));

        (await LoadConversation(clientId)).AgencyReadSeq.Should().Be(20);
    }

    [Fact]
    public async Task Tk32_InvalidReadCursor_Returns400()
    {
        var clientId = Guid.NewGuid();
        var created = await SendOwn(clientId, "К", "есть", "c");
        SetUser(clientId, AppRoles.Client, "К");
        using var http = Client(clientId, AppRoles.Client);
        var path = $"/chat/conversations/{created.ConversationId}/read";

        (await http.PostAsJsonAsync(path, new { })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await http.PostAsJsonAsync(path, new MarkConversationReadBody(0))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await http.PostAsJsonAsync(path, new MarkConversationReadBody(-1))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LoadConversation(clientId)).ClientReadSeq.Should().Be(0);
    }

    [Fact]
    public async Task Tk33_UnreadIgnoresSystemMessagesAndOwnSide()
    {
        await ClearAsync();
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var conversationId = (await Append(new AppendChatMessage(clientId, "К", clientId.ToString(), "К", SenderRole.Client, "до"))).ConversationId;
        SetUser(managerId, AppRoles.Manager, "М");
        using (var http = Client(managerId, AppRoles.Manager))
            (await Read(http, conversationId, 1)).AgencyReadSeq.Should().Be(1);

        await Append(new AppendChatMessage(clientId, "К", clientId.ToString(), "К", SenderRole.Client, "после"));
        await Append(new AppendChatMessage(clientId, "К", managerId.ToString(), "М", SenderRole.Manager, "ответ"));
        await Append(new AppendChatMessage(
            clientId, "К", "system", "Система", SenderRole.System, "системное", Kind: MessageKind.System));

        SetUser(managerId, AppRoles.Manager, "М");
        using var staff = Client(managerId, AppRoles.Manager);
        var staffUnread = await staff.GetFromJsonAsync<StaffUnreadDto>("/chat/unread", Json);
        staffUnread!.Mine.Should().Be(0);
        staffUnread.All.Should().Be(1);
        staffUnread.Total.Should().Be(1);

        SetUser(clientId, AppRoles.Client, "К");
        using var client = Client(clientId, AppRoles.Client);
        var clientUnread = await client.GetFromJsonAsync<ClientUnreadDto>("/chat/unread", Json);
        clientUnread!.Count.Should().Be(1);
    }

    [Fact]
    public async Task Tk34_UnreadBadges_DoNotDoubleCountMine()
    {
        await ClearAsync();
        var client1 = Guid.NewGuid();
        var client2 = Guid.NewGuid();
        var client3 = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await Append(new AppendChatMessage(client1, "К1", client1.ToString(), "К1", SenderRole.Client, "а"));
        await Append(new AppendChatMessage(client1, "К1", client1.ToString(), "К1", SenderRole.Client, "б"));
        await Append(new AppendChatMessage(client2, "К2", client2.ToString(), "К2", SenderRole.Client, "в"));
        await Append(new AppendChatMessage(client2, "К2", client2.ToString(), "К2", SenderRole.Client, "г"));
        await Append(new AppendChatMessage(client2, "К2", client2.ToString(), "К2", SenderRole.Client, "д"));
        var third = await Append(new AppendChatMessage(client3, "К3", client3.ToString(), "К3", SenderRole.Client, "е"));
        SetUser(managerId, AppRoles.Manager, "М");
        using (var http = Client(managerId, AppRoles.Manager))
            await Read(http, third.ConversationId, 1);

        StubManagerClients(managerId, [client1]);
        SetUser(managerId, AppRoles.Manager, "М");
        using var staff = Client(managerId, AppRoles.Manager);
        var unread = await staff.GetFromJsonAsync<StaffUnreadDto>("/chat/unread", Json);
        unread!.Mine.Should().Be(2);
        unread.All.Should().Be(3);
        unread.Total.Should().Be(5);
    }

    [Fact]
    public async Task Tk35_AgencyRead_ClearsUnreadForEveryManager()
    {
        await ClearAsync();
        var clientId = Guid.NewGuid();
        var manager1 = Guid.NewGuid();
        var manager2 = Guid.NewGuid();
        var created = await Append(new AppendChatMessage(clientId, "К", clientId.ToString(), "К", SenderRole.Client, "новое"));
        StubManagerClients(manager1, []);
        StubManagerClients(manager2, []);

        SetUser(manager1, AppRoles.Manager, "М1");
        using (var http = Client(manager1, AppRoles.Manager))
        {
            var before = await http.GetFromJsonAsync<StaffUnreadDto>("/chat/unread", Json);
            before!.Total.Should().Be(1);
        }

        SetUser(manager2, AppRoles.Manager, "М2");
        using (var http = Client(manager2, AppRoles.Manager))
            await Read(http, created.ConversationId, 1);

        SetUser(manager1, AppRoles.Manager, "М1");
        using var again = Client(manager1, AppRoles.Manager);
        var after = await again.GetFromJsonAsync<StaffUnreadDto>("/chat/unread", Json);
        after!.Mine.Should().Be(0);
        after.All.Should().Be(0);
        after.Total.Should().Be(0);
    }

    [Fact]
    public async Task Tk36_ClientUnread_CountsAgencyMessagesAfterOwnCursor()
    {
        var client1 = Guid.NewGuid();
        var client2 = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var conversationId = (await Append(new AppendChatMessage(
            client1, "К1", managerId.ToString(), "М", SenderRole.Manager, "первое"))).ConversationId;
        await Append(new AppendChatMessage(client1, "К1", managerId.ToString(), "М", SenderRole.Manager, "второе"));
        await Append(new AppendChatMessage(client1, "К1", managerId.ToString(), "М", SenderRole.Manager, "третье"));

        SetUser(client1, AppRoles.Client, "К1");
        using var http = Client(client1, AppRoles.Client);
        await Read(http, conversationId, 1);
        var unread = await http.GetFromJsonAsync<ClientUnreadDto>("/chat/unread", Json);
        unread!.Count.Should().Be(2);

        SetUser(client2, AppRoles.Client, "К2");
        using var other = Client(client2, AppRoles.Client);
        var empty = await other.GetFromJsonAsync<ClientUnreadDto>("/chat/unread", Json);
        empty!.Count.Should().Be(0);
    }

    private async Task<ConversationMessageDto> SendOwn(Guid clientId, string name, string text, string clientMessageId)
    {
        StubIdentity(clientId, name, AppRoles.Client);
        SetUser(clientId, AppRoles.Client, name);
        using var http = Client(clientId, AppRoles.Client);
        var response = await http.PostAsJsonAsync("/chat/conversations/me/messages", Body(clientMessageId, text));
        return await ReadOk<ConversationMessageDto>(response);
    }

    private async Task<ConversationMessageDto> SendToConversation(
        Guid userId,
        string role,
        string name,
        Guid conversationId,
        string text,
        string clientMessageId,
        Guid? bookingId = null)
    {
        StubIdentity(userId, name, role);
        SetUser(userId, role, name);
        using var http = Client(userId, role);
        var response = await http.PostAsJsonAsync(
            $"/chat/conversations/{conversationId}/messages",
            Body(clientMessageId, text, bookingId));
        return await ReadOk<ConversationMessageDto>(response);
    }

    private async Task<ConversationMessageDto> SendToClient(
        Guid managerId,
        string name,
        Guid clientId,
        string text,
        string clientMessageId)
    {
        StubIdentity(managerId, name, AppRoles.Manager);
        SetUser(managerId, AppRoles.Manager, name);
        using var http = Client(managerId, AppRoles.Manager);
        var response = await http.PostAsJsonAsync($"/chat/clients/{clientId}/messages", Body(clientMessageId, text));
        return await ReadOk<ConversationMessageDto>(response);
    }

    private async Task<ConversationListDto> List(
        Guid userId,
        string tab,
        int limit = 100,
        string? cursor = null,
        string role = AppRoles.Manager)
    {
        SetUser(userId, role, "Сотрудник");
        using var http = Client(userId, role);
        var path = $"/chat/conversations?tab={tab}&limit={limit}";
        if (!string.IsNullOrEmpty(cursor))
            path += "&cursor=" + Uri.EscapeDataString(cursor);

        var response = await http.GetAsync(path);
        return await ReadOk<ConversationListDto>(response);
    }

    private async Task<MessagePageDto> Messages(Guid userId, string role, Guid conversationId, string? query = null)
    {
        SetUser(userId, role, role == AppRoles.Client ? "Клиент" : "Сотрудник");
        using var http = Client(userId, role);
        var path = $"/chat/conversations/{conversationId}/messages";
        if (!string.IsNullOrEmpty(query))
            path += "?" + query;

        var response = await http.GetAsync(path);
        return await ReadOk<MessagePageDto>(response);
    }

    private static async Task<ReadStateDto> Read(HttpClient http, Guid conversationId, long upToSeq)
    {
        var response = await http.PostAsJsonAsync(
            $"/chat/conversations/{conversationId}/read",
            new MarkConversationReadBody(upToSeq));
        return await ReadOk<ReadStateDto>(response);
    }

    private static async Task<T> ReadOk<T>(HttpResponseMessage response)
    {
        var payload = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, payload);
        var dto = JsonSerializer.Deserialize<T>(payload, Json);
        dto.Should().NotBeNull(payload);
        return dto!;
    }

    private async Task<Guid> SeedMessages(Guid clientId, int count)
    {
        Guid conversationId = Guid.Empty;
        for (var seq = 1; seq <= count; seq++)
        {
            var message = await Append(new AppendChatMessage(
                clientId, "К", clientId.ToString(), "К", SenderRole.Client, "m" + seq));
            conversationId = message.ConversationId;
        }

        return conversationId;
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

    private async Task<int> CountMessages(Guid conversationId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Messages.CountAsync(message => message.ConversationId == conversationId);
    }

    private async Task<IReadOnlyList<Guid>> ExpectedListOrderAsync()
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Conversations.AsNoTracking()
            .OrderByDescending(conversation => conversation.LastMessageAt)
            .ThenByDescending(conversation => conversation.Id)
            .Select(conversation => conversation.Id)
            .ToListAsync();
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

    private void RestoreUser()
    {
        SetUser(ChatApiApplicationFactory.TestUserId, AppRoles.Client, "Test User");
        _fixture.Factory.ApplyConversationClientDefaults();
    }

    private void StubManagerClients(Guid managerId, IReadOnlyList<Guid> clientIds)
    {
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(managerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Ok(clientIds));
    }

    private void StubBookings(Guid clientId, params ClientBookingSnapshot[] bookings)
    {
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(clientId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<ClientBookingSnapshot>.Ok(bookings));
    }

    private static ClientBookingSnapshot ActiveBooking(Guid clientId, Guid managerId, DateTime createdAt) =>
        new(Guid.NewGuid(), clientId, "InProgress", managerId, createdAt);

    private void StubIdentity(Guid userId, string name, string role)
    {
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdentityUserLookup(IdentityLookupStatus.Found, userId, name, role));
    }

    private void StubBookingClient(Guid bookingId, Guid clientId)
    {
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetBookingClientAsync(bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BookingClientLink(BookingClientStatus.Found, clientId));
    }

    private void StubBookingOwner(Guid bookingId, Guid clientId)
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

    private static SendConversationMessageBody Body(string clientMessageId, string text, Guid? bookingId = null) =>
        new(clientMessageId, text, bookingId);

    private static JsonContent AsJson<T>(T value) => JsonContent.Create(value);
}
