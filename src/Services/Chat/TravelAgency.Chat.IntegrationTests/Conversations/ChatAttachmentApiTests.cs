using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Infrastructure.Persistence;
using TravelAgency.Chat.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;
using TravelAgency.Shared.Contracts.Media;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Conversations;

[Collection("Chat API")]
public class ChatAttachmentApiTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ChatApiFixture _fixture;

    public ChatAttachmentApiTests(ChatApiFixture fixture)
    {
        _fixture = fixture;
        _fixture.Factory.ApplyConversationClientDefaults();
    }

    public void Dispose() => _fixture.Factory.ApplyConversationClientDefaults();

    [Fact]
    public async Task Tk24_ClientSendsCheckedAttachment_WithSnapshotAndStatus()
    {
        var clientId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        StubUser(clientId, "К1", AppRoles.Client);
        StubFile(mediaId, clientId, clientId, "photo.jpg", 1200, "image/jpeg", MediaScanStatuses.Clean);

        var sent = await SendAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "m1", "смотри", mediaId);

        sent.Text.Should().Be("смотри");
        var attachment = sent.Attachments.Should().ContainSingle().Subject;
        attachment.MediaId.Should().Be(mediaId);
        attachment.FileName.Should().Be("photo.jpg");
        attachment.SizeBytes.Should().Be(1200);
        attachment.ContentType.Should().Be("image/jpeg");
        attachment.Kind.Should().Be("image");
        attachment.ScanStatus.Should().Be(MediaScanStatuses.Clean);
    }

    [Fact]
    public async Task JpegSentAsFile_IsStoredWithKindFile()
    {
        var clientId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        StubUser(clientId, "К1", AppRoles.Client);
        StubFiles(new MediaFileRecord(
            mediaId,
            clientId.ToString(),
            "image/jpeg",
            "chat-attachment",
            MediaScanStatuses.Clean,
            clientId,
            "исходник.jpg",
            1200,
            true));

        var sent = await SendAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "as-file", "оригинал", mediaId);

        var attachment = sent.Attachments.Should().ContainSingle().Subject;
        attachment.Kind.Should().Be("file");
        attachment.ContentType.Should().Be("image/jpeg");
        attachment.FileName.Should().Be("исходник.jpg");
    }

    [Fact]
    public async Task AttachmentOnlyMessage_IsStored()
    {
        var clientId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        StubUser(clientId, "К1", AppRoles.Client);
        StubFile(mediaId, clientId, clientId, "photo.jpg", 1200, "image/jpeg", MediaScanStatuses.Clean);

        var sent = await SendAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "only-file", "", mediaId);

        sent.Text.Should().BeEmpty();
        sent.Attachments.Should().ContainSingle().Which.MediaId.Should().Be(mediaId);

        SetUser(clientId, AppRoles.Client);
        using var http = Client(clientId, AppRoles.Client);
        var empty = await http.PostAsJsonAsync(
            "/chat/conversations/me/messages",
            new SendConversationMessageBody("empty", "", null, null),
            Json);
        empty.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk25_PendingAttachment_CanBeSent()
    {
        var clientId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        StubUser(clientId, "К1", AppRoles.Client);
        StubFile(mediaId, clientId, clientId, "draft.pdf", 40, "application/pdf", MediaScanStatuses.Pending);

        var sent = await SendAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "m2", "позже", mediaId);

        sent.Attachments.Should().ContainSingle();
        sent.Attachments![0].Kind.Should().Be("file");
        sent.Attachments[0].ScanStatus.Should().Be(MediaScanStatuses.Pending);
    }

    [Fact]
    public async Task Tk26_InvalidAttachment_Is400_AndDoesNotMoveSeq()
    {
        var clientId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        StubUser(clientId, "К1", AppRoles.Client);
        var first = await SendAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "base", "текст");
        var seq = await MaxSeq(first.ConversationId);

        var blocked = File(Guid.NewGuid(), clientId, clientId, "bad.pdf", 10, "application/pdf", MediaScanStatuses.Blocked);
        var foreignOwner = File(Guid.NewGuid(), otherId, clientId, "other.pdf", 10, "application/pdf", MediaScanStatuses.Clean);
        var foreignChat = File(Guid.NewGuid(), clientId, otherId, "chat.pdf", 10, "application/pdf", MediaScanStatuses.Clean);
        var general = File(Guid.NewGuid(), clientId, clientId, "gen.pdf", 10, "application/pdf", "");
        general = general with { Purpose = "general" };
        var unknown = Guid.NewGuid();

        foreach (var sample in new MediaFileRecord?[] { blocked, foreignOwner, foreignChat, general, null })
        {
            var id = sample?.Id ?? unknown;
            if (sample is not null)
                StubFiles(sample);
            else
                StubFiles();

            var response = await PostAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "bad-" + id, "нет", id);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await MaxSeq(first.ConversationId)).Should().Be(seq);
        }
    }

    [Fact]
    public async Task Tk27_MediaDown_BlocksOnlyMessagesWithAttachments()
    {
        var clientId = Guid.NewGuid();
        StubUser(clientId, "К1", AppRoles.Client);
        _fixture.Factory.MediaGrpcClientMock
            .Setup(client => client.GetFilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ServiceUnavailableException("Сервис файлов недоступен."));

        var withFile = await PostAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "down", "файл", Guid.NewGuid());
        withFile.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        var plain = await PostAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "plain", "без файла");
        plain.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk28_FeedShowsLiveStatus_AndStaysReadableWhenMediaIsDown()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        StubUser(clientId, "К1", AppRoles.Client);
        StubUser(managerId, "М", AppRoles.Manager);
        StubBooking(bookingId, clientId);
        StubFile(mediaId, clientId, clientId, "photo.jpg", 80, "image/jpeg", MediaScanStatuses.Pending);

        var sent = await SendAsync(
            clientId,
            AppRoles.Client,
            "/chat/conversations/me/messages",
            "feed",
            "карточка",
            mediaId,
            bookingId);

        StubFile(mediaId, clientId, clientId, "photo.jpg", 80, "image/jpeg", MediaScanStatuses.Clean);
        var clientFeed = await Messages(clientId, AppRoles.Client, sent.ConversationId, "bookingId=" + bookingId);
        var managerFeed = await Messages(managerId, AppRoles.Manager, sent.ConversationId, "bookingId=" + bookingId);
        clientFeed.Messages.Should().ContainSingle();
        clientFeed.Messages[0].Attachments![0].ScanStatus.Should().Be(MediaScanStatuses.Clean);
        clientFeed.Messages[0].Attachments![0].FileName.Should().Be("photo.jpg");
        managerFeed.Messages[0].Attachments![0].ScanStatus.Should().Be(MediaScanStatuses.Clean);

        StubFile(mediaId, clientId, clientId, "photo.jpg", 80, "image/jpeg", MediaScanStatuses.Blocked);
        var blocked = await Messages(clientId, AppRoles.Client, sent.ConversationId, "bookingId=" + bookingId);
        blocked.Messages[0].Attachments![0].ScanStatus.Should().Be(MediaScanStatuses.Blocked);
        blocked.Messages[0].Attachments![0].FileName.Should().BeNull();

        _fixture.Factory.MediaGrpcClientMock
            .Setup(client => client.GetFilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ServiceUnavailableException("Сервис файлов недоступен."));
        var degraded = await Messages(managerId, AppRoles.Manager, sent.ConversationId, "bookingId=" + bookingId);
        degraded.Messages.Should().ContainSingle();
        degraded.Messages[0].Text.Should().Be("карточка");
        degraded.Messages[0].Attachments![0].ScanStatus.Should().BeNull();
        degraded.Messages[0].Attachments![0].FileName.Should().Be("photo.jpg");
    }

    [Fact]
    public async Task Feed_DeletedOrMissingAttachment_HasUnavailableStatus()
    {
        var clientId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        StubUser(clientId, "К1", AppRoles.Client);
        StubFile(mediaId, clientId, clientId, "photo.jpg", 80, "image/jpeg", MediaScanStatuses.Clean);

        var sent = await SendAsync(
            clientId,
            AppRoles.Client,
            "/chat/conversations/me/messages",
            "gone",
            "снимок",
            mediaId);

        StubFiles();
        var feed = await Messages(clientId, AppRoles.Client, sent.ConversationId, "limit=20");
        feed.Messages.Should().ContainSingle();
        feed.Messages[0].Attachments![0].ScanStatus.Should().Be(MediaScanStatuses.Unavailable);
        feed.Messages[0].Attachments![0].FileName.Should().Be("photo.jpg");
        feed.Messages[0].Text.Should().Be("снимок");
    }

    [Fact]
    public async Task Tk29_RepeatClientMessageId_ReturnsStoredMessageWithoutRechecking()
    {
        var clientId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        var calls = 0;
        StubUser(clientId, "К1", AppRoles.Client);
        _fixture.Factory.MediaGrpcClientMock
            .Setup(client => client.GetFilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls++)
            .ReturnsAsync([File(mediaId, clientId, clientId, "photo.jpg", 80, "image/jpeg", MediaScanStatuses.Pending)]);

        var first = await SendAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "same", "раз", mediaId);
        calls.Should().Be(1);

        _fixture.Factory.MediaGrpcClientMock
            .Setup(client => client.GetFilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls++)
            .ReturnsAsync([File(mediaId, clientId, clientId, "photo.jpg", 80, "image/jpeg", MediaScanStatuses.Blocked)]);

        var repeat = await SendAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "same", "два", mediaId);
        repeat.Id.Should().Be(first.Id);
        repeat.Text.Should().Be("раз");
        repeat.Attachments.Should().ContainSingle();
        repeat.Attachments![0].FileName.Should().Be("photo.jpg");
        calls.Should().Be(1);
    }

    [Fact]
    public async Task Send_BindsAttachmentBeforeSave()
    {
        var clientId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        StubUser(clientId, "К1", AppRoles.Client);
        StubFile(mediaId, clientId, clientId, "photo.jpg", 1200, "image/jpeg", MediaScanStatuses.Clean);

        await SendAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "bind-1", "файл", mediaId);

        _fixture.Factory.MediaGrpcClientMock.Verify(
            client => client.BindChatAttachmentsAsync(
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == mediaId),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Send_WhenBindMissesFile_Returns400WithoutSaving()
    {
        var clientId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        StubUser(clientId, "К1", AppRoles.Client);
        StubFile(mediaId, clientId, clientId, "photo.jpg", 1200, "image/jpeg", MediaScanStatuses.Clean);
        _fixture.Factory.MediaGrpcClientMock
            .Setup(client => client.BindChatAttachmentsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var first = await SendAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "base-bind", "текст");
        var seq = await MaxSeq(first.ConversationId);

        var response = await PostAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", "bind-miss", "файл", mediaId);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MaxSeq(first.ConversationId)).Should().Be(seq);
    }

    [Fact]
    public async Task Feed_LoadsScanStatusInBatchesOfAtMost100()
    {
        var clientId = Guid.NewGuid();
        StubUser(clientId, "К1", AppRoles.Client);
        var files = Enumerable.Range(0, 120)
            .Select(_ => File(Guid.NewGuid(), clientId, clientId, "a.pdf", 8, "application/pdf", MediaScanStatuses.Pending))
            .ToArray();
        var batches = new List<int>();
        _fixture.Factory.MediaGrpcClientMock
            .Setup(client => client.GetFilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyCollection<Guid>, CancellationToken>((ids, _) => batches.Add(ids.Count))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                files.Where(file => ids.Contains(file.Id)).ToArray());

        var first = files.Take(60).Select(file => file.Id).ToArray();
        var second = files.Skip(60).Select(file => file.Id).ToArray();
        var sent = await SendManyAsync(clientId, "page-1", "один", first);
        await SendManyAsync(clientId, "page-2", "два", second);
        batches.Clear();

        var feed = await Messages(clientId, AppRoles.Client, sent.ConversationId, "limit=50");

        feed.Messages.Should().HaveCount(2);
        batches.Should().NotBeEmpty();
        batches.Should().OnlyContain(count => count <= 100);
        batches.Sum().Should().Be(120);
    }

    private async Task<ConversationMessageDto> SendManyAsync(
        Guid userId,
        string clientMessageId,
        string text,
        IReadOnlyList<Guid> mediaIds)
    {
        SetUser(userId, AppRoles.Client);
        using var http = Client(userId, AppRoles.Client);
        var response = await http.PostAsJsonAsync(
            "/chat/conversations/me/messages",
            new SendConversationMessageBody(clientMessageId, text, null, mediaIds),
            Json);
        var payload = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, payload);
        return JsonSerializer.Deserialize<ConversationMessageDto>(payload, Json)!;
    }

    private async Task<ConversationMessageDto> SendAsync(
        Guid userId,
        string role,
        string path,
        string clientMessageId,
        string text,
        Guid? mediaId = null,
        Guid? bookingId = null)
    {
        var response = await PostAsync(userId, role, path, clientMessageId, text, mediaId, bookingId);
        var payload = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, payload);
        return JsonSerializer.Deserialize<ConversationMessageDto>(payload, Json)!;
    }

    private async Task<HttpResponseMessage> PostAsync(
        Guid userId,
        string role,
        string path,
        string clientMessageId,
        string text,
        Guid? mediaId = null,
        Guid? bookingId = null)
    {
        SetUser(userId, role);
        using var http = Client(userId, role);
        IReadOnlyList<Guid>? ids = mediaId is Guid id ? [id] : null;
        return await http.PostAsJsonAsync(path, new SendConversationMessageBody(clientMessageId, text, bookingId, ids), Json);
    }

    private async Task<MessagePageDto> Messages(Guid userId, string role, Guid conversationId, string query)
    {
        SetUser(userId, role);
        using var http = Client(userId, role);
        var response = await http.GetAsync($"/chat/conversations/{conversationId}/messages?{query}");
        var payload = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, payload);
        return JsonSerializer.Deserialize<MessagePageDto>(payload, Json)!;
    }

    private async Task<long> MaxSeq(Guid conversationId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Messages
            .Where(message => message.ConversationId == conversationId)
            .Select(message => (long?)message.Seq)
            .MaxAsync() ?? 0;
    }

    private void StubUser(Guid userId, string name, string role)
    {
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(client => client.GetUserAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdentityUserLookup(IdentityLookupStatus.Found, userId, name, role));
    }

    private void StubBooking(Guid bookingId, Guid clientId)
    {
        _fixture.Factory.BookingGrpcClientMock
            .Setup(client => client.GetBookingClientAsync(bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BookingClientLink(BookingClientStatus.Found, clientId));
    }

    private void StubFile(
        Guid mediaId,
        Guid ownerId,
        Guid chatClientId,
        string name,
        long size,
        string contentType,
        string scanStatus) =>
        StubFiles(File(mediaId, ownerId, chatClientId, name, size, contentType, scanStatus));

    private void StubFiles(params MediaFileRecord[] files)
    {
        _fixture.Factory.MediaGrpcClientMock
            .Setup(client => client.GetFilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(files);
    }

    private static MediaFileRecord File(
        Guid mediaId,
        Guid ownerId,
        Guid chatClientId,
        string name,
        long size,
        string contentType,
        string scanStatus) =>
        new(mediaId, ownerId.ToString(), contentType, "chat-attachment", scanStatus, chatClientId, name, size);

    private void SetUser(Guid userId, string role)
    {
        var user = _fixture.Factory.CurrentUserServiceMock;
        user.Setup(item => item.UserId).Returns(userId);
        user.Setup(item => item.Role).Returns(role);
        user.Setup(item => item.IsAuthenticated).Returns(true);
        user.Setup(item => item.DisplayName).Returns("Имя");
        user.Setup(item => item.Rights).Returns(
            role == AppRoles.Admin ? ManagerRights.All :
            role == AppRoles.Manager ? ManagerRights.ExistingManagers :
            []);
    }

    private HttpClient Client(Guid userId, string role)
    {
        var http = _fixture.CreateClient();
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(userId, role));
        return http;
    }
}
