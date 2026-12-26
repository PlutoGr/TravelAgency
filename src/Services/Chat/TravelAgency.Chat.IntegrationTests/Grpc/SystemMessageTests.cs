using FluentAssertions;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.Outbox;
using TravelAgency.Booking.Infrastructure.GrpcClients;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Features.Messages;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Chat.Infrastructure.GrpcServices;
using TravelAgency.Chat.Infrastructure.Persistence;
using TravelAgency.Chat.IntegrationTests.Helpers;
using TravelAgency.Contracts.Grpc.Chat;
using TravelAgency.Shared.Contracts.Authorization;
using TravelAgency.Shared.Infrastructure.GrpcServices;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Grpc;

[Collection("Chat API")]
public class SystemMessageTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTime OccurredAt = new(2026, 6, 1, 11, 0, 0, DateTimeKind.Utc);

    private readonly ChatApiFixture _fixture;

    public SystemMessageTests(ChatApiFixture fixture) => _fixture = fixture;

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
    public async Task ListReferencedMediaIds_ReturnsOnlyFilesInMessages()
    {
        var clientId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        StubIdentity(clientId, "К1", AppRoles.Client);
        _fixture.Factory.MediaGrpcClientMock
            .Setup(client => client.GetFilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new TravelAgency.Chat.Application.Abstractions.MediaFileRecord(
                    mediaId,
                    clientId.ToString(),
                    "application/pdf",
                    "chat-attachment",
                    "clean",
                    clientId,
                    "dogovor.pdf",
                    12)
            ]);
        await SendOwn(clientId, "файл", "ref-1", attachmentId: mediaId);

        var unused = Guid.NewGuid();
        var config = _fixture.Factory.Services.GetRequiredService<IConfiguration>();
        var response = await RawClient().ListReferencedMediaIdsAsync(
            new ListReferencedMediaIdsRequest { Ids = { mediaId.ToString("D"), unused.ToString("D") } },
            new GrpcAuthCallOptionsFactory(config).Create());

        response.Ids.Should().Equal(mediaId.ToString("D"));
    }

    [Fact]
    public async Task Tk15_RealClient_RequiresTheInternalToken()
    {
        var clientId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var raw = RawClient();

        var missing = async () => await raw.AppendSystemMessageAsync(Request(clientId, bookingId));
        (await missing.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.Unauthenticated);

        var wrongConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["GrpcSettings:InternalServiceToken"] = "wrong-token" })
            .Build();
        var wrong = async () => await raw.AppendSystemMessageAsync(
            Request(clientId, bookingId),
            new GrpcAuthCallOptionsFactory(wrongConfig).Create());
        (await wrong.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.Unauthenticated);

        (await CountForClient(clientId)).Should().Be(0);

        var config = _fixture.Factory.Services.GetRequiredService<IConfiguration>();
        var client = new ChatSystemMessageClient(
            raw,
            new GrpcAuthCallOptionsFactory(config),
            NullLogger<ChatSystemMessageClient>.Instance);
        var ack = await client.AppendAsync(new SystemMessageRequest(
            clientId,
            $"booking-created:{bookingId:D}",
            "BookingCreated",
            bookingId,
            DataJson(),
            OccurredAt));

        ack.Created.Should().BeTrue();
        (await CountForClient(clientId)).Should().Be(1);
    }

    [Fact]
    public async Task Tk16_Append_WritesSystemMessageFromTheSnapshot()
    {
        var clientId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        await SendOwn(clientId, "первое", "a");
        await SendOwn(clientId, "второе", "b");

        var response = await Call(Request(clientId, bookingId));

        response.Created.Should().BeTrue();
        response.Seq.Should().Be(3);
        var message = await LoadByKey($"booking-created:{bookingId:D}");
        message.Kind.Should().Be(MessageKind.System);
        message.SenderRole.Should().Be(SenderRole.System);
        message.SenderId.Should().Be(ChatMessage.SystemSenderId);
        message.SenderName.Should().Be(ChatMessage.SystemSenderName);
        message.BookingId.Should().Be(bookingId);
        message.EventType.Should().Be("BookingCreated");
        message.EventData.Should().Contain("Анталья, 7 ночей");
        message.Text.Should().Be("Создана заявка: Анталья, 7 ночей");
        message.CreatedAt.Should().Be(OccurredAt);
        message.Seq.Should().Be(3);
    }

    [Fact]
    public async Task Tk17_Repeat_ReturnsTheSameMessage()
    {
        var clientId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var first = await Call(Request(clientId, bookingId));
        var second = await Call(Request(clientId, bookingId));

        second.Created.Should().BeFalse();
        second.MessageId.Should().Be(first.MessageId);
        second.Seq.Should().Be(first.Seq);
        (await CountForClient(clientId)).Should().Be(1);
    }

    [Fact]
    public async Task Tk18_ParallelRepeats_CreateOneMessageWithoutSeqGaps()
    {
        var clientId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var request = Request(clientId, bookingId);
        var calls = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Call(request)));

        calls.Count(item => item.Created).Should().Be(1);
        calls.Select(item => item.MessageId).Distinct().Should().ContainSingle();
        calls.Select(item => item.Seq).Distinct().Should().ContainSingle().Which.Should().Be(1);
        var conversation = await LoadConversation(clientId);
        conversation.LastSeq.Should().Be(1);
        (await CountForClient(clientId)).Should().Be(1);
    }

    [Fact]
    public async Task Tk19_MissingChat_UsesIdentityName_AndSurvivesIdentityOutage()
    {
        var named = Guid.NewGuid();
        var bookingNamed = Guid.NewGuid();
        StubIdentity(named, "Клиент К2", AppRoles.Client);
        await Call(Request(named, bookingNamed));
        var namedChat = await LoadConversation(named);
        namedChat.ClientName.Should().Be("Клиент К2");
        namedChat.LastSeq.Should().Be(1);

        SetUser(Guid.NewGuid(), AppRoles.Manager, "М");
        using var http = Client(Guid.NewGuid(), AppRoles.Manager);
        var list = await http.GetFromJsonAsync<ConversationListDto>("/chat/conversations?tab=all&limit=100", Json);
        list!.Items.Should().Contain(item => item.ClientId == named && item.ClientName == "Клиент К2");

        var empty = Guid.NewGuid();
        var bookingEmpty = Guid.NewGuid();
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(item => item.GetUserAsync(empty, It.IsAny<CancellationToken>()))
            .ReturnsAsync(IdentityUserLookup.Unavailable(empty));
        var saved = await Call(Request(empty, bookingEmpty));
        saved.Created.Should().BeTrue();
        saved.Seq.Should().Be(1);
        (await LoadConversation(empty)).ClientName.Should().BeEmpty();
    }

    [Fact]
    public async Task Tk20_InvalidArgument_DoesNotWrite()
    {
        var clientId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var before = await CountForClient(clientId);
        var cases = new[]
        {
            Request(clientId, bookingId, client: ""),
            Request(clientId, bookingId, key: " "),
            Request(clientId, bookingId, key: new string('k', 201)),
            Request(clientId, bookingId, type: "ProposalSent"),
            Request(clientId, bookingId, data: "[]"),
            Request(clientId, bookingId, data: new string('я', 4097))
        };

        foreach (var request in cases)
        {
            var act = async () => await Call(request);
            (await act.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.InvalidArgument);
        }

        (await CountForClient(clientId)).Should().Be(before);
    }

    [Fact]
    public async Task Tk21_SystemMessage_IsNotUnread_AndRaisesTheList()
    {
        var olderClient = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        try
        {
            _fixture.Factory.Clock.UtcNow = new DateTimeOffset(2098, 12, 1, 10, 0, 0, TimeSpan.Zero);
            await SendOwn(olderClient, "старый диалог", "old");
            _fixture.Factory.Clock.UtcNow = new DateTimeOffset(2098, 6, 1, 10, 0, 0, TimeSpan.Zero);
            var human = await SendOwn(clientId, "вопрос", "q");
            SetUser(Guid.NewGuid(), AppRoles.Manager, "М");
            using (var manager = Client(Guid.NewGuid(), AppRoles.Manager))
            {
                var read = await manager.PostAsJsonAsync(
                    $"/chat/conversations/{human.ConversationId}/read",
                    new MarkConversationReadBody(human.Seq));
                read.StatusCode.Should().Be(HttpStatusCode.OK);
            }

            var response = await Call(
                Request(clientId, bookingId, occurredAt: "2099-03-01T08:00:00.0000000Z"));
            response.Created.Should().BeTrue();

            SetUser(clientId, AppRoles.Client, "Клиент");
            using var clientHttp = Client(clientId, AppRoles.Client);
            var unread = await clientHttp.GetFromJsonAsync<ClientUnreadDto>("/chat/unread", Json);
            unread!.Count.Should().Be(0);

            SetUser(Guid.NewGuid(), AppRoles.Manager, "М");
            using var listHttp = Client(Guid.NewGuid(), AppRoles.Manager);
            var list = await listHttp.GetFromJsonAsync<ConversationListDto>("/chat/conversations?tab=all&limit=100", Json);
            var item = list!.Items.Single(row => row.ClientId == clientId);
            var older = list.Items.Single(row => row.ClientId == olderClient);
            item.UnreadCount.Should().Be(0);
            item.LastMessageText.Should().Be("Создана заявка: Анталья, 7 ночей");
            list.Items.ToList().IndexOf(item).Should().BeLessThan(list.Items.ToList().IndexOf(older));
        }
        finally
        {
            Restore();
        }
    }

    [Fact]
    public async Task Tk22_Feed_ShowsTheCardByBooking_AndHidesItWithoutBooking()
    {
        var clientId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        StubIdentity(clientId, "Клиент", AppRoles.Client);
        var withBooking = await SendOwn(clientId, "по заявке", "book", bookingId);
        await SendOwn(clientId, "просто так", "free");
        await Call(Request(clientId, bookingId));

        SetUser(clientId, AppRoles.Client, "Клиент");
        using var http = Client(clientId, AppRoles.Client);
        var all = await Messages(http, withBooking.ConversationId, "");
        var byBooking = await Messages(http, withBooking.ConversationId, $"?bookingId={bookingId:D}");
        var without = await Messages(http, withBooking.ConversationId, "?withoutBooking=true");

        all.Should().Contain(item => item.Event != null && item.Event.Type == "BookingCreated" && item.BookingId == bookingId);
        byBooking.Should().Contain(item => item.Event != null && item.BookingId == bookingId);
        without.Should().NotContain(item => item.Event != null);
        all.Where(item => item.Kind != "System").Should().OnlyContain(item => item.Event == null);

        SetUser(otherId, AppRoles.Client, "Чужой");
        using var other = Client(otherId, AppRoles.Client);
        (await other.GetAsync($"/chat/conversations/{withBooking.ConversationId}/messages")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Tk23_PublishesOnce_AndSkipsTheRepeat()
    {
        var clientId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        _fixture.Factory.Events.Reset();

        await Call(Request(clientId, bookingId));
        var first = _fixture.Factory.Events.Published.Where(item => item.ClientId == clientId).ToList();
        first.Should().ContainSingle(item => item.Name == "MessageCreated" && item.Message!.Event!.Type == "BookingCreated");
        first.Should().ContainSingle(item => item.Name == "ConversationUpdated");

        var count = _fixture.Factory.Events.Published.Count;
        var repeat = await Call(Request(clientId, bookingId));
        repeat.Created.Should().BeFalse();
        _fixture.Factory.Events.Published.Should().HaveCount(count);
    }

    [Fact]
    public async Task Tk24_HumanMessage_FollowsTheCard()
    {
        var clientId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        StubIdentity(clientId, "Клиент", AppRoles.Client);
        var card = await Call(Request(clientId, bookingId));
        var first = await SendOwn(clientId, "ещё вопрос", "human-1", bookingId);
        first.Seq.Should().Be(card.Seq + 1);
        var repeat = await SendOwn(clientId, "ещё вопрос", "human-1", bookingId);
        repeat.Id.Should().Be(first.Id);
        (await CountForClient(clientId)).Should().Be(2);

        SetUser(clientId, AppRoles.Client, "Клиент");
        using var http = Client(clientId, AppRoles.Client);
        var read = await http.PostAsJsonAsync(
            $"/chat/conversations/{first.ConversationId}/read",
            new MarkConversationReadBody(card.Seq));
        read.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private ChatInternalService.ChatInternalServiceClient RawClient()
    {
        var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions
        {
            HttpHandler = _fixture.Factory.Server.CreateHandler()
        });
        return new ChatInternalService.ChatInternalServiceClient(channel);
    }

    private async Task<AppendSystemMessageResponse> Call(AppendSystemMessageRequest request)
    {
        var config = _fixture.Factory.Services.GetRequiredService<IConfiguration>();
        return await RawClient().AppendSystemMessageAsync(request, new GrpcAuthCallOptionsFactory(config).Create());
    }

    private static AppendSystemMessageRequest Request(
        Guid clientId,
        Guid bookingId,
        string? client = null,
        string? key = null,
        string? type = null,
        string? data = null,
        string? occurredAt = null) =>
        new()
        {
            ClientId = client ?? clientId.ToString("D"),
            EventKey = key ?? $"booking-created:{bookingId:D}",
            EventType = type ?? "BookingCreated",
            BookingId = bookingId.ToString("D"),
            DataJson = data ?? DataJson(),
            OccurredAt = occurredAt ?? "2026-06-01T11:00:00.0000000Z"
        };

    private static string DataJson() =>
        """{"tourId":"99999999-8888-7777-6666-555555555555","tourTitle":"Анталья, 7 ночей","durationDays":7,"createdAt":"2026-06-01T11:00:00.0000000Z"}""";

    private async Task<ConversationMessageDto> SendOwn(
        Guid clientId,
        string text,
        string clientMessageId,
        Guid? bookingId = null,
        Guid? attachmentId = null)
    {
        StubIdentity(clientId, "Клиент", AppRoles.Client);
        if (bookingId is Guid owned)
        {
            _fixture.Factory.BookingGrpcClientMock
                .Setup(item => item.GetBookingClientAsync(owned, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BookingClientLink(BookingClientStatus.Found, clientId));
        }

        SetUser(clientId, AppRoles.Client, "Клиент");
        using var http = Client(clientId, AppRoles.Client);
        IReadOnlyList<Guid>? attachments = attachmentId is Guid id ? [id] : null;
        var response = await http.PostAsJsonAsync(
            "/chat/conversations/me/messages",
            new SendConversationMessageBody(clientMessageId, text, bookingId, attachments));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ConversationMessageDto>(Json))!;
    }

    private async Task<IReadOnlyList<ConversationMessageDto>> Messages(HttpClient http, Guid conversationId, string query)
    {
        var response = await http.GetAsync($"/chat/conversations/{conversationId}/messages{query}");
        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadFromJsonAsync<MessagePageDto>(Json);
        return page!.Messages;
    }

    private async Task<ChatMessage> LoadByKey(string eventKey)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Messages.AsNoTracking().SingleAsync(item => item.EventKey == eventKey);
    }

    private async Task<ChatConversation> LoadConversation(Guid clientId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Conversations.AsNoTracking().SingleAsync(item => item.ClientId == clientId);
    }

    private async Task<int> CountForClient(Guid clientId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        var conversation = await db.Conversations.AsNoTracking().SingleOrDefaultAsync(item => item.ClientId == clientId);
        if (conversation is null)
            return 0;
        return await db.Messages.CountAsync(item => item.ConversationId == conversation.Id);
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
        user.Setup(item => item.UserId).Returns(userId);
        user.Setup(item => item.Role).Returns(role);
        user.Setup(item => item.DisplayName).Returns(name);
        user.Setup(item => item.IsAuthenticated).Returns(true);
        user.Setup(item => item.Rights).Returns(
            role == AppRoles.Admin ? ManagerRights.All :
            role == AppRoles.Manager ? ManagerRights.ExistingManagers :
            []);
    }

    private void StubIdentity(Guid userId, string name, string role)
    {
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(item => item.GetUserAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdentityUserLookup(IdentityLookupStatus.Found, userId, name, role));
    }

    private void Restore()
    {
        SetUser(ChatApiApplicationFactory.TestUserId, AppRoles.Client, "Test User");
        _fixture.Factory.ApplyConversationClientDefaults();
    }
}

public class SystemMessageFailureTests
{
    [Fact]
    public async Task DatabaseFailure_IsUnavailable()
    {
        var messages = new Mock<IChatMessageRepository>();
        messages
            .Setup(item => item.AppendTrackedAsync(It.IsAny<AppendChatMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException("База недоступна."));
        var conversations = new Mock<IChatConversationRepository>();
        var identity = new Mock<TravelAgency.Chat.Application.Abstractions.IIdentityGrpcClient>();
        identity
            .Setup(item => item.GetUsersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(IdentityUsersLookup.Unavailable());
        var service = new AppendSystemMessageService(
            messages.Object,
            conversations.Object,
            new ConversationSupport(new Mock<IBookingGrpcClient>().Object, identity.Object, conversations.Object),
            new Mock<IChatEventPublisher>().Object,
            NullLogger<AppendSystemMessageService>.Instance);
        var grpc = new ChatInternalGrpcService(
            service,
            messages.Object,
            new TravelAgency.Chat.Application.Access.ChatAccessGuard(
                new ConversationSupport(new Mock<IBookingGrpcClient>().Object, identity.Object, conversations.Object)));
        var clientId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();

        var act = async () => await grpc.AppendSystemMessage(
            new AppendSystemMessageRequest
            {
                ClientId = clientId.ToString("D"),
                EventKey = $"booking-created:{bookingId:D}",
                EventType = "BookingCreated",
                BookingId = bookingId.ToString("D"),
                DataJson = """{"tourTitle":"Анталья, 7 ночей"}""",
                OccurredAt = "2026-06-01T11:00:00.0000000Z"
            },
            new TestServerCallContext());

        (await act.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.Unavailable);
    }

    private sealed class TestServerCallContext : ServerCallContext
    {
        protected override string MethodCore => "AppendSystemMessage";
        protected override string HostCore => "localhost";
        protected override string PeerCore => "peer";
        protected override DateTime DeadlineCore => DateTime.UtcNow.AddMinutes(1);
        protected override Metadata RequestHeadersCore { get; } = [];
        protected override CancellationToken CancellationTokenCore => CancellationToken.None;
        protected override Metadata ResponseTrailersCore { get; } = [];
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore { get; } = new(null, []);
        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) =>
            throw new NotSupportedException();
        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }
}
