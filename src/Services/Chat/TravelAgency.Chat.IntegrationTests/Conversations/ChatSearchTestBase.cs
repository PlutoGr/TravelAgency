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
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Chat.Domain.ValueObjects;
using TravelAgency.Chat.Infrastructure.Persistence;
using TravelAgency.Chat.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Conversations;

public abstract class ChatSearchTestBase : IAsyncLifetime
{
    protected static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ChatApiFixture _fixture;

    protected ChatSearchTestBase(ChatApiFixture fixture) => _fixture = fixture;

    public async Task InitializeAsync()
    {
        _fixture.Factory.ApplyConversationClientDefaults();
        await ClearAsync();
    }

    public async Task DisposeAsync()
    {
        _fixture.Factory.ApplyConversationClientDefaults();
        await ClearAsync();
    }

    protected async Task<SearchBody> Search(
        Guid userId,
        string role,
        Guid conversationId,
        string q,
        string? extra = null)
    {
        var result = await Get(userId, role, SearchPath(conversationId, q, extra));
        result.Status.Should().Be(HttpStatusCode.OK, result.Body);
        var body = JsonSerializer.Deserialize<SearchBody>(result.Body, Json);
        body.Should().NotBeNull(result.Body);
        return body!;
    }

    protected async Task<ConversationListDto> List(
        Guid userId,
        string tab,
        string? q = null,
        bool withQuery = false,
        int limit = 100,
        string? cursor = null,
        string role = AppRoles.Manager)
    {
        var result = await Get(userId, role, ListPath(tab, limit, cursor, q, withQuery));
        result.Status.Should().Be(HttpStatusCode.OK, result.Body);
        var body = JsonSerializer.Deserialize<ConversationListDto>(result.Body, Json);
        body.Should().NotBeNull(result.Body);
        return body!;
    }

    protected async Task<HttpResult> Get(Guid userId, string role, string path)
    {
        SetUser(userId, role, role == AppRoles.Client ? "Клиент" : "Сотрудник");
        using var http = Client(userId, role);
        return await Send(http, path);
    }

    protected static async Task<HttpResult> Send(HttpClient http, string path)
    {
        using var response = await http.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        return new HttpResult(response.StatusCode, body, response.Content.Headers.ContentType?.MediaType);
    }

    protected static void AssertProblem(HttpResult result, HttpStatusCode status)
    {
        result.Status.Should().Be(status, result.Body);
        result.MediaType.Should().Be("application/problem+json");
        using var json = JsonDocument.Parse(result.Body);
        json.RootElement.GetProperty("status").GetInt32().Should().Be((int)status);
        json.RootElement.TryGetProperty("seqs", out _).Should().BeFalse();
    }

    protected async Task<MessagePageDto> Messages(Guid userId, string role, Guid conversationId, long aroundSeq)
    {
        var result = await Get(userId, role, $"/chat/conversations/{conversationId}/messages?aroundSeq={aroundSeq}");
        result.Status.Should().Be(HttpStatusCode.OK, result.Body);
        var body = JsonSerializer.Deserialize<MessagePageDto>(result.Body, Json);
        body.Should().NotBeNull();
        return body!;
    }

    protected async Task<ConversationMessageDto> SendOwn(Guid clientId, string name, string text, string clientMessageId)
    {
        StubIdentity(clientId, name, AppRoles.Client);
        SetUser(clientId, AppRoles.Client, name);
        using var http = Client(clientId, AppRoles.Client);
        var response = await http.PostAsJsonAsync(
            "/chat/conversations/me/messages",
            new SendConversationMessageBody(clientMessageId, text, null));
        var payload = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, payload);
        return JsonSerializer.Deserialize<ConversationMessageDto>(payload, Json)!;
    }

    protected async Task<Guid> Say(
        Guid clientId,
        string clientName,
        string text,
        SenderRole role = SenderRole.Client,
        string? senderName = null,
        Guid? senderId = null,
        Guid? bookingId = null,
        IReadOnlyList<ChatAttachment>? attachments = null,
        MessageKind kind = MessageKind.Human)
    {
        var message = await Append(new AppendChatMessage(
            clientId,
            clientName,
            kind == MessageKind.System
                ? ChatMessage.SystemSenderId
                : (senderId ?? clientId).ToString(),
            senderName ?? (kind == MessageKind.System ? ChatMessage.SystemSenderName : clientName),
            role,
            text,
            bookingId,
            Attachments: attachments,
            Kind: kind));
        return message.ConversationId;
    }

    protected void AdvanceMinutes(int minutes = 1) =>
        _fixture.Factory.Clock.UtcNow = _fixture.Factory.Clock.UtcNow.AddMinutes(minutes);

    protected void StubManagerClients(Guid managerId, IReadOnlyList<Guid> clientIds) =>
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(managerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Ok(clientIds));

    protected void StubBookingUnavailable() =>
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Unavailable());

    protected void StubIdentity(Guid userId, string name, string role) =>
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdentityUserLookup(IdentityLookupStatus.Found, userId, name, role));

    protected void StubScans(params MediaFileRecord[] files)
    {
        var byId = files.ToDictionary(file => file.Id);
        _fixture.Factory.MediaGrpcClientMock
            .Setup(x => x.GetFilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                (IReadOnlyList<MediaFileRecord>)ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList());
    }

    protected void StubMediaDown() =>
        _fixture.Factory.MediaGrpcClientMock
            .Setup(x => x.GetFilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ServiceUnavailableException("Сервис файлов недоступен."));

    protected static ChatAttachment File(string name, Guid? mediaId = null, string contentType = "application/pdf") =>
        ChatAttachment.Create(mediaId ?? Guid.NewGuid(), name, 12, contentType, AttachmentKind.File);

    protected static MediaFileRecord Scan(Guid id, string name, string status, string contentType = "application/pdf") =>
        new(id, "owner", contentType, "chat-attachment", status, null, name, 12);

    protected static string SearchPath(Guid id, string? q, string? extra = null, bool withQuery = true)
    {
        var parts = new List<string>();
        if (withQuery)
            parts.Add("q=" + Uri.EscapeDataString(q ?? string.Empty));
        if (!string.IsNullOrEmpty(extra))
            parts.Add(extra);

        var path = $"/chat/conversations/{id}/search";
        return parts.Count == 0 ? path : path + "?" + string.Join('&', parts);
    }

    protected static string ListPath(string tab, int limit, string? cursor, string? q, bool withQuery)
    {
        var parts = new List<string> { $"tab={tab}", $"limit={limit}" };
        if (cursor is not null)
            parts.Add("cursor=" + Uri.EscapeDataString(cursor));
        if (withQuery)
            parts.Add("q=" + Uri.EscapeDataString(q ?? string.Empty));
        return "/chat/conversations?" + string.Join('&', parts);
    }

    protected async Task<int> CountMessages(Guid conversationId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Messages.CountAsync(message => message.ConversationId == conversationId);
    }

    private async Task<ChatMessage> Append(AppendChatMessage draft)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IChatMessageRepository>();
        return await repository.AppendAsync(draft);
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
        user.Setup(x => x.Rights).Returns(
            role == AppRoles.Admin ? ManagerRights.All :
            role == AppRoles.Manager ? ManagerRights.ExistingManagers :
            []);
    }

    protected HttpClient CreateAnonymousClient()
    {
        var http = _fixture.CreateClient();
        http.DefaultRequestHeaders.Authorization = null;
        return http;
    }

    protected sealed record SearchBody(long[] Seqs, int Total);

    protected readonly record struct HttpResult(HttpStatusCode Status, string Body, string? MediaType);
}
