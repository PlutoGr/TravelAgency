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

namespace TravelAgency.Chat.IntegrationTests;

[Collection("Chat API")]
public class LegacyBookingChatTests
{
    private static readonly string[] LegacyResponseFields =
    [
        "id",
        "bookingId",
        "senderId",
        "senderName",
        "senderRole",
        "text",
        "attachments",
        "createdAt"
    ];

    private readonly ChatApiFixture _fixture;

    public LegacyBookingChatTests(ChatApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Tk8_HubSend_PutsBothBookingsIntoOneClientChat()
    {
        var clientId = Guid.NewGuid();
        var bookingA = Guid.NewGuid();
        var bookingB = Guid.NewGuid();
        var user = _fixture.Factory.CurrentUserServiceMock;
        user.Setup(x => x.UserId).Returns(clientId);
        user.Setup(x => x.Role).Returns(AppRoles.Client);
        StubClient(bookingA, clientId);
        StubClient(bookingB, clientId);
        StubIdentity(clientId, "Клиент", AppRoles.Client);

        try
        {
            var token = JwtTokenHelper.GenerateToken(clientId, AppRoles.Client);
            await using var connection = CreateHubConnection(token);
            await connection.StartAsync();

            await connection.InvokeAsync("SendMessage", bookingA, "в заявку А", (IReadOnlyList<string>?)null);
            await connection.InvokeAsync("SendMessage", bookingB, "в заявку Б", (IReadOnlyList<string>?)null);
        }
        finally
        {
            RestoreUser();
        }

        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        var conversation = await db.Conversations.SingleAsync(c => c.ClientId == clientId);
        var messages = await db.Messages
            .Where(m => m.ConversationId == conversation.Id)
            .OrderBy(m => m.Seq)
            .ToListAsync();

        conversation.LastSeq.Should().Be(2);
        messages.Should().HaveCount(2);
        messages[0].Seq.Should().Be(1);
        messages[0].BookingId.Should().Be(bookingA);
        messages[1].Seq.Should().Be(2);
        messages[1].BookingId.Should().Be(bookingB);
    }

    [Fact]
    public async Task Tk9_GetBookingMessages_ReturnsOnlyThatBookingInSeqOrderAndLegacyShape()
    {
        var clientId = Guid.NewGuid();
        var bookingA = Guid.NewGuid();
        var bookingB = Guid.NewGuid();
        await Append(new AppendChatMessage(clientId, "Клиент", "client", "Имя", SenderRole.Client, "я-первое", bookingA));
        await Append(new AppendChatMessage(clientId, "Клиент", "client", "Имя", SenderRole.Client, "чужая заявка", bookingB));
        await Append(new AppendChatMessage(clientId, "Клиент", "client", "Имя", SenderRole.Client, "а-второе", bookingA));
        StubAccess(bookingA, canAccess: true, canWrite: true);

        using var client = _fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken());

        var response = await client.GetAsync($"/chat/booking/{bookingA}/messages");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(json);
        var items = document.RootElement.EnumerateArray().ToList();
        items.Should().HaveCount(2);
        items[0].GetProperty("text").GetString().Should().Be("я-первое");
        items[1].GetProperty("text").GetString().Should().Be("а-второе");
        items[0].GetProperty("bookingId").GetGuid().Should().Be(bookingA);
        items[1].GetProperty("bookingId").GetGuid().Should().Be(bookingA);
        foreach (var item in items)
            item.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(LegacyResponseFields);

        var dto = await response.Content.ReadFromJsonAsync<IReadOnlyList<ChatMessageDto>>();
        dto.Should().NotBeNull();
        dto!.Select(m => m.Text).Should().Equal("я-первое", "а-второе");
    }

    [Fact]
    public async Task Tk10_LegacyPath_KeepsBookingPermissions()
    {
        var clientId = Guid.NewGuid();
        var foreignBooking = Guid.NewGuid();
        var managerBooking = Guid.NewGuid();
        await Append(new AppendChatMessage(clientId, "Клиент", "owner", "Владелец", SenderRole.Client, "секрет", foreignBooking));
        await Append(new AppendChatMessage(clientId, "Клиент", "owner", "Владелец", SenderRole.Client, "для менеджера", managerBooking));

        StubAccess(foreignBooking, canAccess: false, canWrite: false);
        StubClient(foreignBooking, clientId);
        using (var client = _fixture.CreateClient())
        {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(role: AppRoles.Client));
            var denied = await client.GetAsync($"/chat/booking/{foreignBooking}/messages");
            denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        var foreignToken = JwtTokenHelper.GenerateToken(role: AppRoles.Client);
        await using (var connection = CreateHubConnection(foreignToken))
        {
            await connection.StartAsync();
            var send = async () => await connection.InvokeAsync(
                "SendMessage", foreignBooking, "нельзя", (IReadOnlyList<string>?)null);
            await send.Should().ThrowAsync<HubException>();
        }

        (await CountByBooking(foreignBooking)).Should().Be(1);

        StubAccess(managerBooking, canAccess: true, canWrite: false);
        StubClient(managerBooking, clientId);
        var user = _fixture.Factory.CurrentUserServiceMock;
        user.Setup(x => x.Role).Returns(AppRoles.Manager);
        try
        {
            using var client = _fixture.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(role: AppRoles.Manager));
            var read = await client.GetAsync($"/chat/booking/{managerBooking}/messages");
            read.StatusCode.Should().Be(HttpStatusCode.OK);
            var messages = await read.Content.ReadFromJsonAsync<IReadOnlyList<ChatMessageDto>>();
            messages.Should().ContainSingle(m => m.Text == "для менеджера");

            await using var connection = CreateHubConnection(JwtTokenHelper.GenerateToken(role: AppRoles.Manager));
            await connection.StartAsync();
            var send = async () => await connection.InvokeAsync(
                "SendMessage", managerBooking, "не пишу", (IReadOnlyList<string>?)null);
            await send.Should().ThrowAsync<HubException>();
        }
        finally
        {
            RestoreUser();
        }

        (await CountByBooking(managerBooking)).Should().Be(1);
    }

    private void StubIdentity(Guid userId, string name, string role)
    {
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdentityUserLookup(IdentityLookupStatus.Found, userId, name, role));
    }

    private void StubClient(Guid bookingId, Guid clientId)
    {
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetBookingClientIdAsync(
                It.Is<Guid>(id => id == bookingId),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(clientId);
    }

    private void StubAccess(Guid bookingId, bool canAccess, bool canWrite)
    {
        var mock = _fixture.Factory.BookingGrpcClientMock;
        mock.Setup(x => x.ValidateBookingAccessAsync(
                It.Is<Guid>(id => id == bookingId),
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(canAccess);
        mock.Setup(x => x.CanWriteBookingAsync(
                It.Is<Guid>(id => id == bookingId),
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(canWrite);
    }

    private void RestoreUser()
    {
        var user = _fixture.Factory.CurrentUserServiceMock;
        user.Setup(x => x.UserId).Returns(ChatApiApplicationFactory.TestUserId);
        user.Setup(x => x.Role).Returns(AppRoles.Client);
        user.Setup(x => x.DisplayName).Returns("Test User");
    }

    private async Task Append(AppendChatMessage draft)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IChatMessageRepository>();
        await repository.AppendAsync(draft);
    }

    private async Task<int> CountByBooking(Guid bookingId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Messages.CountAsync(m => m.BookingId == bookingId);
    }

    private HubConnection CreateHubConnection(string accessToken)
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
}
