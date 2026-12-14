using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using TravelAgency.Chat.API.Hubs;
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

namespace TravelAgency.Chat.IntegrationTests.Hubs;

[Collection("Chat API")]
public sealed class ChatRealtimeTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(400);

    private readonly ChatApiFixture _fixture;

    public ChatRealtimeTests(ChatApiFixture fixture) => _fixture = fixture;

    public async Task InitializeAsync()
    {
        ResetHost();
        await ClearAsync();
    }

    public Task DisposeAsync()
    {
        ResetHost();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Tk1_RestSend_ReachesJoinedManager_AndEchoesToClient()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var conversationId = await SeedAsync(clientId);
        await using var client = await ConnectAsync(clientId, AppRoles.Client);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);
        await manager.Connection.InvokeAsync("JoinConversation", conversationId);

        var sent = await SendOwnAsync(clientId, "tk1", "Можно на неделю позже?");

        var echoed = await WaitAsync(client.Messages, item => item.Message.Id == sent.Id);
        var delivered = await WaitAsync(manager.Messages, item => item.Message.Id == sent.Id);
        SameMessage(echoed.Message, sent);
        SameMessage(delivered.Message, sent);
        echoed.ConversationId.Should().Be(conversationId);
        delivered.ConversationId.Should().Be(conversationId);
    }

    [Fact]
    public async Task Tk2_StaffReceivesListUpdate_OtherClientDoesNot()
    {
        var clientId = Guid.NewGuid();
        var otherClientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await SeedAsync(clientId);
        await using var other = await ConnectAsync(otherClientId, AppRoles.Client);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);

        var sent = await SendOwnAsync(clientId, "tk2", "Список");

        var delivered = await WaitAsync(manager.Messages, item => item.Message.Id == sent.Id);
        delivered.ConversationId.Should().Be(sent.ConversationId);
        await NotSeenAsync(other.Messages, item => item.ConversationId == sent.ConversationId);
    }

    [Fact]
    public async Task Tk3_RestAndLegacyHubSend_BothPublishMessageCreated_LegacyEventStays()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var conversationId = await SeedAsync(clientId);
        StubBookingClient(bookingId, clientId);
        await using var client = await ConnectAsync(clientId, AppRoles.Client);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);
        await client.Connection.InvokeAsync("JoinBookingGroup", bookingId);
        await manager.Connection.InvokeAsync("JoinBookingGroup", bookingId);

        SetUser(managerId, AppRoles.Manager, "Менеджер");
        var rest = await SendToConversationAsync(managerId, AppRoles.Manager, conversationId, "tk3-rest", "Через REST");
        var restEvent = await WaitAsync(client.Messages, item => item.Message.Id == rest.Id);
        (await WaitAsync(manager.Messages, item => item.Message.Id == rest.Id)).Message.Text.Should().Be("Через REST");
        SameMessage(restEvent.Message, rest);

        await manager.Connection.InvokeAsync("SendMessage", bookingId, "Через хаб", (IReadOnlyList<string>?)null);
        var legacy = await WaitAsync(client.Legacy, item => item.Text == "Через хаб" && item.BookingId == bookingId);
        legacy.SenderId.Should().Be(managerId.ToString());
        legacy.SenderRole.Should().Be(nameof(SenderRole.Manager));
        var created = await WaitAsync(client.Messages, item => item.Message.Text == "Через хаб");
        created.ConversationId.Should().Be(conversationId);
        (await WaitAsync(manager.Messages, item => item.Message.Id == created.Message.Id)).Message.Text.Should().Be("Через хаб");
        (await WaitAsync(manager.Legacy, item => item.Id == legacy.Id)).BookingId.Should().Be(bookingId);
    }

    [Fact]
    public async Task Tk4_JoinConversation_AllowsOwnAndStaff_RejectsForeignChat()
    {
        var clientId = Guid.NewGuid();
        var otherClientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var ownId = await SeedAsync(clientId);
        var foreignId = await SeedAsync(otherClientId);
        await using var client = await ConnectAsync(clientId, AppRoles.Client);
        await using var other = await ConnectAsync(otherClientId, AppRoles.Client);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);

        await client.Connection.InvokeAsync("JoinConversation", ownId);
        var foreign = async () => await client.Connection.InvokeAsync("JoinConversation", foreignId);
        await foreign.Should().ThrowAsync<HubException>();
        await manager.Connection.InvokeAsync("JoinConversation", foreignId);
        await other.Connection.InvokeAsync("JoinConversation", foreignId);

        await manager.Connection.InvokeAsync("Typing", foreignId);
        await WaitAsync(other.Typing, item => item.ConversationId == foreignId);
        await NotSeenAsync(client.Typing, item => item.ConversationId == foreignId);
        await NotSeenAsync(client.Messages, item => item.ConversationId == foreignId);
    }

    [Fact]
    public async Task Tk5_ConnectionJoinsRoleGroups()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var guestId = Guid.NewGuid();

        await using var client = await ConnectAsync(clientId, AppRoles.Client);
        await using var guest = await ConnectAsync(guestId, "Guest");
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);
        await WaitAsync(client.Presence, item => item.Subject == "agency" && item.Online);
        guest.Presence.Should().BeEmpty();
        manager.Presence.Should().NotContain(item => item.Subject == "agency");

        await using var admin = await ConnectAsync(adminId, AppRoles.Admin);
        await QuietAsync();
        client.Presence.Count(item => item.Subject == "agency").Should().Be(1);

        await client.DisposeAsync();
        await WaitAsync(manager.Presence, item => IsUser(item, clientId) && !item.Online);
        await WaitAsync(admin.Presence, item => IsUser(item, clientId) && !item.Online);
        guest.Presence.Should().BeEmpty();

        await using var clientAgain = await ConnectAsync(clientId, AppRoles.Client);
        await WaitAsync(manager.Presence, item => IsUser(item, clientId) && item.Online);
        await WaitAsync(admin.Presence, item => IsUser(item, clientId) && item.Online);
        clientAgain.Presence.Should().NotContain(item => IsUser(item, clientId));
        guest.Presence.Should().BeEmpty();

        await admin.DisposeAsync();
        await QuietAsync();
        await manager.DisposeAsync();
        await WaitAsync(clientAgain.Presence, item => item.Subject == "agency" && !item.Online);
        guest.Presence.Should().BeEmpty();

        await using var adminAgain = await ConnectAsync(adminId, AppRoles.Admin);
        await WaitAsync(clientAgain.Presence, item => item.Subject == "agency" && item.Online);
        adminAgain.Presence.Should().NotContain(item => item.Subject == "agency");
        guest.Presence.Should().BeEmpty();

        await using var managerAgain = await ConnectAsync(managerId, AppRoles.Manager);
        var toGuest = await SendToClientAsync(managerId, guestId, "tk5-guest", "Только гостю");
        await WaitAsync(guest.Messages, item => item.Message.Id == toGuest.Id);
        await WaitAsync(managerAgain.Messages, item => item.Message.Id == toGuest.Id);
        await WaitAsync(adminAgain.Messages, item => item.Message.Id == toGuest.Id);
        await NotSeenAsync(clientAgain.Messages, item => item.Message.Id == toGuest.Id);

        var own = await SendOwnAsync(clientId, "tk5-own", "Своё");
        await WaitAsync(clientAgain.Messages, item => item.Message.Id == own.Id);
        await WaitAsync(managerAgain.Messages, item => item.Message.Id == own.Id);
        await NotSeenAsync(guest.Messages, item => item.ConversationId == own.ConversationId);
    }

    [Fact]
    public async Task Tk6_ReadCursorMove_PublishesReadUpTo()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var conversationId = await SeedAsync(clientId, 3);
        await using var client = await ConnectAsync(clientId, AppRoles.Client);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);

        await MarkReadAsync(managerId, AppRoles.Manager, conversationId, 3);
        await WaitAsync(client.Reads, item => item.ConversationId == conversationId && item.Side == "agency" && item.Seq == 3);
        await WaitAsync(manager.Reads, item => item.ConversationId == conversationId && item.Side == "agency" && item.Seq == 3);

        await MarkReadAsync(clientId, AppRoles.Client, conversationId, 2);
        await WaitAsync(manager.Reads, item => item.ConversationId == conversationId && item.Side == "client" && item.Seq == 2);
    }

    [Fact]
    public async Task Tk7_ReadCursorUnchanged_DoesNotPublish()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var conversationId = await SeedAsync(clientId, 3);
        await AdvanceAsync(conversationId, ConversationReadSide.Agency, 3, managerId);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);

        await MarkReadAsync(managerId, AppRoles.Manager, conversationId, 3);
        await MarkReadAsync(managerId, AppRoles.Manager, conversationId, 1);
        await NotSeenAsync(manager.Reads, item => item.ConversationId == conversationId);
    }

    [Fact]
    public async Task Tk8_Typing_GoesToOthersWithIdentityName_AndStoresNothing()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var otherManagerId = Guid.NewGuid();
        var conversationId = await SeedAsync(clientId);
        StubIdentity(managerId, "Игорь Сидоров", AppRoles.Manager);
        StubIdentity(clientId, "Анна Клиент", AppRoles.Client);
        var before = await CountsAsync();
        await using var client = await ConnectAsync(clientId, AppRoles.Client);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);
        await using var other = await ConnectAsync(otherManagerId, AppRoles.Manager);
        await client.Connection.InvokeAsync("JoinConversation", conversationId);
        await manager.Connection.InvokeAsync("JoinConversation", conversationId);
        await other.Connection.InvokeAsync("JoinConversation", conversationId);

        await manager.Connection.InvokeAsync("Typing", conversationId);
        var toClient = await WaitAsync(client.Typing, item => item.ConversationId == conversationId);
        toClient.Side.Should().Be("agency");
        toClient.AuthorName.Should().Be("Игорь Сидоров");
        manager.Typing.Should().BeEmpty();

        await client.Connection.InvokeAsync("Typing", conversationId);
        var toStaff = await WaitAsync(manager.Typing, item => item.ConversationId == conversationId && item.Side == "client");
        toStaff.AuthorName.Should().Be("Анна Клиент");
        (await WaitAsync(other.Typing, item => item.Side == "client")).AuthorName.Should().Be("Анна Клиент");
        client.Typing.Should().NotContain(item => item.Side == "client");
        (await CountsAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk9_Typing_DropsCallsInsideThreeSeconds()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var conversationId = await SeedAsync(clientId);
        StubIdentity(managerId, "Менеджер", AppRoles.Manager);
        var start = Utc(10, 0, 0);
        At(start);
        await using var client = await ConnectAsync(clientId, AppRoles.Client);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);
        await client.Connection.InvokeAsync("JoinConversation", conversationId);
        await manager.Connection.InvokeAsync("JoinConversation", conversationId);

        await manager.Connection.InvokeAsync("Typing", conversationId);
        At(start.AddSeconds(1));
        await manager.Connection.InvokeAsync("Typing", conversationId);
        At(start.AddSeconds(2));
        await manager.Connection.InvokeAsync("Typing", conversationId);
        At(start.AddSeconds(3));
        await manager.Connection.InvokeAsync("Typing", conversationId);

        await WaitAsync(client.Typing, _ => client.Typing.Count >= 2);
        await QuietAsync();
        client.Typing.Should().HaveCount(2);
    }

    [Fact]
    public async Task Tk10_TypingWithoutJoin_IsRejected()
    {
        var clientId = Guid.NewGuid();
        var otherClientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var ownId = await SeedAsync(clientId);
        var foreignId = await SeedAsync(otherClientId);
        await using var client = await ConnectAsync(clientId, AppRoles.Client);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);
        await manager.Connection.InvokeAsync("JoinConversation", ownId);

        var own = async () => await client.Connection.InvokeAsync("Typing", ownId);
        var foreign = async () => await client.Connection.InvokeAsync("Typing", foreignId);
        await own.Should().ThrowAsync<HubException>();
        await foreign.Should().ThrowAsync<HubException>();

        await client.Connection.InvokeAsync("JoinConversation", ownId);
        await client.Connection.InvokeAsync("LeaveConversation", ownId);
        var afterLeave = async () => await client.Connection.InvokeAsync("Typing", ownId);
        await afterLeave.Should().ThrowAsync<HubException>();
        await NotSeenAsync(manager.Typing, item => item.ConversationId == ownId || item.ConversationId == foreignId);
    }

    [Fact]
    public async Task Tk11_TypingName_EmptyUntilIdentityAnswers_ThenCached()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var conversationId = await SeedAsync(clientId);
        var calls = 0;
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(managerId, It.IsAny<CancellationToken>()))
            .Returns((Guid userId, CancellationToken _) =>
            {
                calls++;
                var lookup = calls == 1
                    ? IdentityUserLookup.Unavailable(userId)
                    : new IdentityUserLookup(IdentityLookupStatus.Found, userId, "Игорь Сидоров", AppRoles.Manager);
                return Task.FromResult(lookup);
            });

        var start = Utc(12, 0, 0);
        At(start);
        await using var client = await ConnectAsync(clientId, AppRoles.Client);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);
        await client.Connection.InvokeAsync("JoinConversation", conversationId);
        await manager.Connection.InvokeAsync("JoinConversation", conversationId);

        await manager.Connection.InvokeAsync("Typing", conversationId);
        (await WaitAsync(client.Typing, item => item.ConversationId == conversationId)).AuthorName.Should().BeEmpty();

        At(start.AddSeconds(3));
        await manager.Connection.InvokeAsync("Typing", conversationId);
        (await WaitAsync(client.Typing, item => item.AuthorName == "Игорь Сидоров")).Side.Should().Be("agency");

        At(start.AddSeconds(6));
        await manager.Connection.InvokeAsync("Typing", conversationId);
        await WaitAsync(client.Typing, _ => client.Typing.Count >= 3);
        calls.Should().Be(2);
        client.Typing.Last().AuthorName.Should().Be("Игорь Сидоров");
    }

    [Fact]
    public async Task Tk12_ClientPresence_EdgesOnlyWhenCountCrossesZero()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var visit = Utc(11, 30, 0);
        At(Utc(11, 0, 0));
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);

        await using var first = await ConnectAsync(clientId, AppRoles.Client);
        await WaitAsync(manager.Presence, item => IsUser(item, clientId) && item.Online);
        await using var second = await ConnectAsync(clientId, AppRoles.Client);
        await QuietAsync();
        manager.Presence.Count(item => IsUser(item, clientId)).Should().Be(1);

        await first.DisposeAsync();
        await QuietAsync();
        manager.Presence.Count(item => IsUser(item, clientId)).Should().Be(1);

        At(visit);
        await second.DisposeAsync();
        var offline = await WaitAsync(manager.Presence, item => IsUser(item, clientId) && !item.Online);
        SameTime(offline.LastSeenAt, visit);
        var row = await LoadPresenceAsync(clientId);
        row.Should().NotBeNull();
        row!.IsStaff.Should().BeFalse();
        SameTime(row.LastSeenAt, visit);
        (await CountPresenceAsync(clientId)).Should().Be(1);
    }

    [Fact]
    public async Task Tk13_AgencyPresence_EdgesOnlyWhenLastStaffLeaves()
    {
        var clientId = Guid.NewGuid();
        var firstManager = Guid.NewGuid();
        var secondManager = Guid.NewGuid();
        At(Utc(9, 0, 0));
        await using var client = await ConnectAsync(clientId, AppRoles.Client);

        await using var manager = await ConnectAsync(firstManager, AppRoles.Manager);
        await WaitAsync(client.Presence, item => item.Subject == "agency" && item.Online);
        manager.Presence.Should().NotContain(item => item.Subject == "agency");
        await using var other = await ConnectAsync(secondManager, AppRoles.Manager);
        await QuietAsync();
        client.Presence.Count(item => item.Subject == "agency").Should().Be(1);

        At(Utc(10, 0, 0));
        await manager.DisposeAsync();
        await QuietAsync();
        client.Presence.Count(item => item.Subject == "agency").Should().Be(1);

        At(Utc(10, 5, 0));
        await other.DisposeAsync();
        var offline = await WaitAsync(client.Presence, item => item.Subject == "agency" && !item.Online);
        SameTime(offline.LastSeenAt, Utc(10, 5, 0));
        client.Presence.Should().OnlyContain(item => item.Subject == "agency");
    }

    [Fact]
    public async Task Tk14_Join_ShowsLatestStaffVisitWithoutStaffIdentity()
    {
        var clientId = Guid.NewGuid();
        var conversationId = await SeedAsync(clientId);
        await RecordVisitAsync(Guid.NewGuid(), Utc(10, 0, 0), staff: true);
        await RecordVisitAsync(Guid.NewGuid(), Utc(10, 20, 0), staff: true);
        await RecordVisitAsync(Guid.NewGuid(), Utc(10, 5, 0), staff: true);
        await RecordVisitAsync(clientId, Utc(11, 0, 0), staff: false);
        await using var client = await ConnectAsync(clientId, AppRoles.Client);

        await client.Connection.InvokeAsync("JoinConversation", conversationId);

        var presence = await WaitAsync(client.Presence, item => item.Subject == "agency" && !item.Online);
        SameTime(presence.LastSeenAt, Utc(10, 20, 0));
        client.Presence.Should().OnlyContain(item => item.Subject == "agency");
    }

    [Fact]
    public async Task Tk15_Join_ReturnsCurrentCounterpart_AndEmptyVisitWhenNone()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var conversationId = await SeedAsync(clientId);
        await RecordVisitAsync(Guid.NewGuid(), Utc(10, 0, 0), staff: true);
        await RecordVisitAsync(Guid.NewGuid(), Utc(10, 5, 0), staff: true);
        await using var client = await ConnectAsync(clientId, AppRoles.Client);

        // Пока сотрудников нет, снимок берёт самое позднее время из базы.
        await client.Connection.InvokeAsync("JoinConversation", conversationId);
        SameTime((await WaitAsync(client.Presence, item => item.Subject == "agency" && !item.Online)).LastSeenAt, Utc(10, 5, 0));
        await client.Connection.InvokeAsync("LeaveConversation", conversationId);

        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);
        await manager.Connection.InvokeAsync("JoinConversation", conversationId);
        var clientOnline = await WaitAsync(manager.Presence, item => IsUser(item, clientId) && item.Online);
        clientOnline.LastSeenAt.Should().BeNull();

        await WaitAsync(client.Presence, item => item.Subject == "agency" && item.Online);
        var before = client.Presence.Count;
        await client.Connection.InvokeAsync("JoinConversation", conversationId);
        await WaitNewAsync(client.Presence, before, item => item.Subject == "agency" && item.Online);

        var beforeDisconnect = client.Presence.Count;
        await manager.DisposeAsync();
        await WaitNewAsync(
            client.Presence,
            beforeDisconnect,
            item => item.Subject == "agency" && !item.Online && item.LastSeenAt is not null);
        await ClearPresenceAsync();
        await client.Connection.InvokeAsync("LeaveConversation", conversationId);
        var mark = client.Presence.Count;
        await client.Connection.InvokeAsync("JoinConversation", conversationId);
        var empty = await WaitNewAsync(client.Presence, mark, item => item.Subject == "agency" && !item.Online);
        empty.LastSeenAt.Should().BeNull();
    }

    [Fact]
    public async Task Tk16_RevokedSession_ClosesPresence_AndCannotReconnect()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var visit = Utc(13, 15, 0);
        At(visit);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);
        await using var client = await ConnectAsync(clientId, AppRoles.Client, sessionVersion: 1);
        await WaitAsync(manager.Presence, item => IsUser(item, clientId) && item.Online);

        _fixture.Factory.Sessions.Revoke(clientId);
        _fixture.Factory.Revocations.Push(clientId);
        var offline = await WaitAsync(manager.Presence, item => IsUser(item, clientId) && !item.Online);
        SameTime(offline.LastSeenAt, visit);
        SameTime((await LoadPresenceAsync(clientId))!.LastSeenAt, visit);
        var registry = _fixture.Factory.Services.GetRequiredService<ChatConnectionRegistry>();
        registry.ConnectionCount(clientId).Should().Be(0);

        var onlineBefore = manager.Presence.Count(item => IsUser(item, clientId) && item.Online);
        await using var rejected = Open(clientId, AppRoles.Client, sessionVersion: 1);
        try
        {
            await rejected.Connection.StartAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception)
        {
            // Соединение отклонено до завершения старта.
        }

        await NotSeenAsync(rejected.Messages, _ => true);
        await NotSeenAsync(rejected.Presence, _ => true);
        registry.ConnectionCount(clientId).Should().Be(0);
        await QuietAsync();
        manager.Presence.Count(item => IsUser(item, clientId) && item.Online).Should().Be(onlineBefore);
        rejected.Connection.State.Should().NotBe(HubConnectionState.Connected);
    }

    [Fact]
    public async Task Tk17_FirstMessage_PublishesConversationUpdated_SecondDoesNot()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await using var client = await ConnectAsync(clientId, AppRoles.Client);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);

        var first = await SendOwnAsync(clientId, "tk17-1", "Первое");
        await WaitAsync(manager.Updates, id => id == first.ConversationId);
        await WaitAsync(client.Updates, id => id == first.ConversationId);
        await WaitAsync(manager.Messages, item => item.Message.Id == first.Id);

        var second = await SendOwnAsync(clientId, "tk17-2", "Второе");
        await WaitAsync(manager.Messages, item => item.Message.Id == second.Id);
        manager.Updates.Should().Equal(first.ConversationId);
        client.Updates.Should().Equal(first.ConversationId);
    }

    [Fact]
    public async Task IdempotentResend_PublishesLiveEventsAgain()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);

        var first = await SendOwnAsync(clientId, "retry-1", "Первое");
        await WaitAsync(manager.Messages, item => item.Message.Id == first.Id);
        await WaitAsync(manager.Updates, id => id == first.ConversationId);

        var messagesBeforeRetry = manager.Messages.Count;
        var updatesBeforeRetry = manager.Updates.Count;
        var repeated = await SendOwnAsync(clientId, "retry-1", "Первое");
        repeated.Id.Should().Be(first.Id);
        await WaitUntilAsync(() => manager.Messages.Count > messagesBeforeRetry);
        await WaitUntilAsync(() => manager.Updates.Count > updatesBeforeRetry);

        var second = await SendOwnAsync(clientId, "retry-2", "Второе");
        await WaitAsync(manager.Messages, item => item.Message.Id == second.Id);
        var updatesAfterSecond = manager.Updates.Count;

        var beforeSecondRetry = manager.Messages.Count;
        var repeatedSecond = await SendOwnAsync(clientId, "retry-2", "Второе");
        repeatedSecond.Id.Should().Be(second.Id);
        await WaitUntilAsync(() => manager.Messages.Count > beforeSecondRetry);
        await QuietAsync();
        manager.Updates.Count.Should().Be(updatesAfterSecond);
    }

    [Fact]
    public async Task OlderVisit_DoesNotReplaceNewerOne()
    {
        var userId = Guid.NewGuid();
        await RecordVisitAsync(userId, Utc(10, 5, 0), staff: true);
        await RecordVisitAsync(userId, Utc(10, 0, 0), staff: false);

        var row = await LoadPresenceAsync(userId);
        row.Should().NotBeNull();
        SameTime(row!.LastSeenAt, Utc(10, 5, 0));
        row.IsStaff.Should().BeTrue();
    }

    [Fact]
    public async Task LaterOffline_IsNotRewoundByEarlierVisit()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var earlier = Utc(18, 10, 0);
        var later = Utc(18, 20, 0);
        At(earlier);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);

        _fixture.Factory.VisitGate.HoldNext();
        try
        {
            await using (var first = await ConnectAsync(clientId, AppRoles.Client))
            {
                await WaitAsync(manager.Presence, item => IsUser(item, clientId) && item.Online);
            }

            await _fixture.Factory.VisitGate.WaitForEntryAsync().WaitAsync(TimeSpan.FromSeconds(5));
            At(later);
            await using (var second = await ConnectAsync(clientId, AppRoles.Client))
            {
                await WaitAsync(manager.Presence, item => IsUser(item, clientId) && item.Online);
            }

            var fresh = await WaitAsync(
                manager.Presence,
                item => IsUser(item, clientId) && !item.Online && SameInstant(item.LastSeenAt, later));
            SameTime(fresh.LastSeenAt, later);

            _fixture.Factory.VisitGate.Release();
            await QuietAsync();

            var last = manager.Presence.ToArray().Last(item => IsUser(item, clientId) && !item.Online);
            SameTime(last.LastSeenAt, later);
            SameTime((await LoadPresenceAsync(clientId))!.LastSeenAt, later);
        }
        finally
        {
            _fixture.Factory.VisitGate.Release();
        }
    }

    [Fact]
    public async Task Tk18_BroadcastFailure_KeepsSavedMessage_AndLogs()
    {
        var clientId = Guid.NewGuid();
        _fixture.Factory.Events.Failure = new InvalidOperationException("рассылка недоступна");
        _fixture.Factory.Logs.Clear();

        var sent = await SendOwnAsync(clientId, "tk18", "Секретное сообщение");

        sent.Text.Should().Be("Секретное сообщение");
        _fixture.Factory.Logs.Errors.Should().Contain(line => line.Contains("Не удалось разослать", StringComparison.Ordinal));
        _fixture.Factory.Logs.Errors.Should().NotContain(line => line.Contains("Секретное сообщение", StringComparison.Ordinal));
        var page = await LoadAfterAsync(clientId, sent.ConversationId, 0);
        page.Messages.Should().ContainSingle(message => message.Id == sent.Id && message.Seq == sent.Seq);
    }

    [Fact]
    public async Task Tk19_AfterDisconnect_AfterSeqReturnsMissedMessagesOnce()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var conversationId = await SeedAsync(clientId);
        var known = await LastSeqAsync(conversationId);
        await using (var manager = await ConnectAsync(managerId, AppRoles.Manager))
        {
            await manager.Connection.InvokeAsync("JoinConversation", conversationId);
        }

        var first = await SendOwnAsync(clientId, "tk19-1", "Раз");
        var second = await SendOwnAsync(clientId, "tk19-2", "Два");
        var page = await LoadAfterAsync(managerId, conversationId, known, AppRoles.Manager);

        page.Messages.Select(message => message.Seq).Should().Equal(first.Seq, second.Seq);
        page.Messages.Select(message => message.Id).Should().Equal(first.Id, second.Id);
        page.Messages.Should().BeInAscendingOrder(message => message.Seq);
    }

    [Fact]
    public async Task Tk21_Restart_RegistryIsEmptyUntilReconnect_VisitsStayInDatabase()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var conversationId = await SeedAsync(clientId);
        var visit = Utc(16, 40, 0);
        At(visit);
        await using (var client = await ConnectAsync(clientId, AppRoles.Client))
        {
            _ = client;
        }

        await using var stillOpen = await ConnectAsync(clientId, AppRoles.Client);
        var restarted = _fixture.Factory.CreateRestartedHost();
        await restarted.InitializeAsync();
        try
        {
            using var warmup = restarted.CreateClient();
            var registry = restarted.Services.GetRequiredService<ChatConnectionRegistry>();
            registry.ConnectionCount(clientId).Should().Be(0);
            registry.IsOnline(clientId).Should().BeFalse();

            await using var manager = await ConnectAsync(restarted, managerId, AppRoles.Manager);
            await manager.Connection.InvokeAsync("JoinConversation", conversationId);
            var snapshot = await WaitAsync(manager.Presence, item => IsUser(item, clientId));
            snapshot.Online.Should().BeFalse();
            SameTime(snapshot.LastSeenAt, visit);
            manager.Presence.Should().NotContain(item => IsUser(item, clientId) && item.Online);

            await using var reconnected = await ConnectAsync(restarted, clientId, AppRoles.Client);
            await WaitAsync(manager.Presence, item => IsUser(item, clientId) && item.Online);
            SameTime((await LoadPresenceAsync(clientId))!.LastSeenAt, visit);
        }
        finally
        {
            await restarted.DisposeAsync();
        }
    }

    [Fact]
    public async Task ReconnectDuringVisitWrite_DropsStaleOffline()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var visit = Utc(18, 0, 0);
        At(visit);
        await using var manager = await ConnectAsync(managerId, AppRoles.Manager);

        _fixture.Factory.VisitGate.Hold();
        try
        {
            await using (var first = await ConnectAsync(clientId, AppRoles.Client))
            {
                await WaitAsync(manager.Presence, item => IsUser(item, clientId) && item.Online);
            }

            await _fixture.Factory.VisitGate.WaitForEntryAsync().WaitAsync(TimeSpan.FromSeconds(5));
            var beforeReconnect = manager.Presence.Count;
            await using var again = await ConnectAsync(clientId, AppRoles.Client);
            await WaitNewAsync(manager.Presence, beforeReconnect, item => IsUser(item, clientId) && item.Online);

            _fixture.Factory.VisitGate.Release();
            await QuietAsync();

            manager.Presence.ToArray()
                .Skip(beforeReconnect)
                .Should()
                .NotContain(item => IsUser(item, clientId) && !item.Online);
            _fixture.Factory.Services.GetRequiredService<ChatConnectionRegistry>().IsOnline(clientId).Should().BeTrue();
            (await LoadPresenceAsync(clientId)).Should().NotBeNull();
            again.Presence.Should().NotContain(item => IsUser(item, clientId));
        }
        finally
        {
            _fixture.Factory.VisitGate.Release();
        }

        var watcherId = Guid.NewGuid();
        await using var watcher = await ConnectAsync(watcherId, AppRoles.Client);
        await manager.DisposeAsync();
        await WaitAsync(watcher.Presence, item => item.Subject == "agency" && !item.Online);

        _fixture.Factory.VisitGate.Hold();
        try
        {
            await using (var staff = await ConnectAsync(managerId, AppRoles.Manager))
            {
                await WaitAsync(watcher.Presence, item => item.Subject == "agency" && item.Online);
            }

            await _fixture.Factory.VisitGate.WaitForEntryAsync().WaitAsync(TimeSpan.FromSeconds(5));
            var beforeStaff = watcher.Presence.Count;
            await using var staffAgain = await ConnectAsync(managerId, AppRoles.Manager);
            await WaitNewAsync(watcher.Presence, beforeStaff, item => item.Subject == "agency" && item.Online);

            _fixture.Factory.VisitGate.Release();
            await QuietAsync();

            watcher.Presence.ToArray()
                .Skip(beforeStaff)
                .Should()
                .NotContain(item => item.Subject == "agency" && !item.Online);
            _fixture.Factory.Services.GetRequiredService<ChatConnectionRegistry>().IsAgencyOnline.Should().BeTrue();
            (await LoadPresenceAsync(managerId)).Should().NotBeNull();
            _ = staffAgain;
        }
        finally
        {
            _fixture.Factory.VisitGate.Release();
        }
    }

    private void ResetHost()
    {
        _fixture.Factory.Events.Failure = null;
        _fixture.Factory.Sessions.Clear();
        _fixture.Factory.Logs.Clear();
        _fixture.Factory.VisitGate.Release();
        _fixture.Factory.ApplyConversationClientDefaults();
        SetUser(ChatApiApplicationFactory.TestUserId, AppRoles.Client, "Test User");
    }

    private LiveConnection Open(Guid userId, string role, long? sessionVersion = null) =>
        LiveConnection.Open(_fixture.Factory, userId, role, sessionVersion);

    private async Task<LiveConnection> ConnectAsync(Guid userId, string role, long? sessionVersion = null) =>
        await ConnectAsync(_fixture.Factory, userId, role, sessionVersion);

    private static async Task<LiveConnection> ConnectAsync(
        ChatApiApplicationFactory factory,
        Guid userId,
        string role,
        long? sessionVersion = null)
    {
        var live = LiveConnection.Open(factory, userId, role, sessionVersion);
        await live.Connection.StartAsync();
        return live;
    }

    private void SetUser(Guid userId, string role, string name)
    {
        var user = _fixture.Factory.CurrentUserServiceMock;
        user.Setup(x => x.UserId).Returns(userId);
        user.Setup(x => x.Role).Returns(role);
        user.Setup(x => x.DisplayName).Returns(name);
        user.Setup(x => x.IsAuthenticated).Returns(true);
    }

    private void At(DateTime utc) => _fixture.Factory.Clock.UtcNow = new DateTimeOffset(utc);

    private static DateTime Utc(int hour, int minute, int second) =>
        new(2026, 4, 1, hour, minute, second, DateTimeKind.Utc);

    private void StubIdentity(Guid userId, string name, string role)
    {
        _fixture.Factory.IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdentityUserLookup(IdentityLookupStatus.Found, userId, name, role));
    }

    private void StubBookingClient(Guid bookingId, Guid clientId)
    {
        _fixture.Factory.BookingGrpcClientMock
            .Setup(x => x.GetBookingClientIdAsync(bookingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(clientId);
    }

    private async Task<ConversationMessageDto> SendOwnAsync(Guid clientId, string clientMessageId, string text)
    {
        StubIdentity(clientId, "Клиент", AppRoles.Client);
        SetUser(clientId, AppRoles.Client, "Клиент");
        return await PostMessageAsync(clientId, AppRoles.Client, "/chat/conversations/me/messages", clientMessageId, text);
    }

    private async Task<ConversationMessageDto> SendToConversationAsync(
        Guid userId,
        string role,
        Guid conversationId,
        string clientMessageId,
        string text)
    {
        StubIdentity(userId, "Менеджер", role);
        SetUser(userId, role, "Менеджер");
        return await PostMessageAsync(userId, role, $"/chat/conversations/{conversationId}/messages", clientMessageId, text);
    }

    private Task<ConversationMessageDto> SendToClientAsync(Guid managerId, Guid clientId, string clientMessageId, string text)
    {
        StubIdentity(managerId, "Менеджер", AppRoles.Manager);
        StubIdentity(clientId, "Клиент", AppRoles.Client);
        SetUser(managerId, AppRoles.Manager, "Менеджер");
        return PostMessageAsync(managerId, AppRoles.Manager, $"/chat/clients/{clientId}/messages", clientMessageId, text);
    }

    private async Task<ConversationMessageDto> PostMessageAsync(
        Guid userId,
        string role,
        string path,
        string clientMessageId,
        string text)
    {
        using var http = Http(userId, role);
        var response = await http.PostAsJsonAsync(path, new SendConversationMessageBody(clientMessageId, text, null), Json);
        return await ReadOkAsync<ConversationMessageDto>(response);
    }

    private async Task MarkReadAsync(Guid userId, string role, Guid conversationId, long seq)
    {
        SetUser(userId, role, role == AppRoles.Client ? "Клиент" : "Менеджер");
        using var http = Http(userId, role);
        var response = await http.PostAsJsonAsync(
            $"/chat/conversations/{conversationId}/read",
            new MarkConversationReadBody(seq),
            Json);
        await ReadOkAsync<ReadStateDto>(response);
    }

    private async Task<MessagePageDto> LoadAfterAsync(Guid userId, Guid conversationId, long afterSeq, string role = AppRoles.Client)
    {
        SetUser(userId, role, role == AppRoles.Client ? "Клиент" : "Менеджер");
        using var http = Http(userId, role);
        var response = await http.GetAsync($"/chat/conversations/{conversationId}/messages?afterSeq={afterSeq}");
        return await ReadOkAsync<MessagePageDto>(response);
    }

    private HttpClient Http(Guid userId, string role)
    {
        var http = _fixture.CreateClient();
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(userId, role));
        return http;
    }

    private static async Task<T> ReadOkAsync<T>(HttpResponseMessage response)
    {
        var payload = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(payload);
        var dto = JsonSerializer.Deserialize<T>(payload, Json);
        dto.Should().NotBeNull(payload);
        return dto!;
    }

    private async Task<Guid> SeedAsync(Guid clientId, int count = 1)
    {
        Guid conversationId = Guid.Empty;
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IChatMessageRepository>();
        for (var index = 0; index < count; index++)
        {
            var message = await repository.AppendAsync(new AppendChatMessage(
                clientId,
                "Клиент",
                clientId.ToString(),
                "Клиент",
                SenderRole.Client,
                "seed-" + index));
            conversationId = message.ConversationId;
        }

        return conversationId;
    }

    private async Task AdvanceAsync(Guid conversationId, ConversationReadSide side, long seq, Guid readerId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IChatConversationRepository>();
        await repository.AdvanceReadAsync(conversationId, side, seq, readerId);
    }

    private async Task RecordVisitAsync(Guid userId, DateTime seenAt, bool staff)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IChatPresenceRepository>();
        await repository.RecordVisitAsync(userId, seenAt, staff);
    }

    private async Task<ChatPresence?> LoadPresenceAsync(Guid userId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Presences.AsNoTracking().SingleOrDefaultAsync(row => row.UserId == userId);
    }

    private async Task<int> CountPresenceAsync(Guid userId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Presences.CountAsync(row => row.UserId == userId);
    }

    private async Task<long> LastSeqAsync(Guid conversationId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Messages.Where(message => message.ConversationId == conversationId).MaxAsync(message => message.Seq);
    }

    private async Task<(int Messages, int Conversations, int Presence)> CountsAsync()
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return (await db.Messages.CountAsync(), await db.Conversations.CountAsync(), await db.Presences.CountAsync());
    }

    private async Task ClearAsync()
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM chat_messages");
        await db.Database.ExecuteSqlRawAsync("DELETE FROM chat_conversations");
        await db.Database.ExecuteSqlRawAsync("DELETE FROM chat_presence");
    }

    private async Task ClearPresenceAsync()
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM chat_presence");
    }

    private static void SameMessage(ConversationMessageDto actual, ConversationMessageDto expected)
    {
        actual.Id.Should().Be(expected.Id);
        actual.ConversationId.Should().Be(expected.ConversationId);
        actual.Seq.Should().Be(expected.Seq);
        actual.ClientMessageId.Should().Be(expected.ClientMessageId);
        actual.Text.Should().Be(expected.Text);
        actual.SenderId.Should().Be(expected.SenderId);
        actual.SenderRole.Should().Be(expected.SenderRole);
        actual.Kind.Should().Be(expected.Kind);
        actual.BookingId.Should().Be(expected.BookingId);
    }

    private static bool SameInstant(DateTime? value, DateTime expected)
    {
        if (value is not DateTime time)
            return false;

        var utc = time.Kind switch
        {
            DateTimeKind.Utc => time,
            DateTimeKind.Local => time.ToUniversalTime(),
            _ => DateTime.SpecifyKind(time, DateTimeKind.Utc)
        };
        return utc == expected;
    }

    private static void SameTime(DateTime? actual, DateTime expected)
    {
        actual.Should().NotBeNull();
        var value = actual!.Value;
        var utc = value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
        utc.Should().Be(expected);
    }

    private static bool IsUser(PresenceNote note, Guid userId) =>
        Guid.TryParse(note.Subject, out var parsed) && parsed == userId;

    private static async Task<T> WaitAsync<T>(ConcurrentQueue<T> queue, Func<T, bool> match)
    {
        var start = Stopwatch.StartNew();
        while (start.Elapsed < WaitLimit)
        {
            foreach (var item in queue.ToArray())
            {
                if (match(item))
                    return item;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("Событие не пришло.");
    }

    private static async Task<T> WaitNewAsync<T>(ConcurrentQueue<T> queue, int previousCount, Func<T, bool> match)
        where T : class
    {
        var start = Stopwatch.StartNew();
        while (start.Elapsed < WaitLimit)
        {
            var items = queue.ToArray();
            if (items.Length > previousCount)
            {
                var found = items.Skip(previousCount).FirstOrDefault(match);
                if (found is not null)
                    return found;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("Новое событие не пришло.");
    }

    private static async Task NotSeenAsync<T>(ConcurrentQueue<T> queue, Func<T, bool> match)
    {
        var start = Stopwatch.StartNew();
        while (start.Elapsed < Quiet)
        {
            queue.ToArray().Should().NotContain(item => match(item));
            await Task.Delay(20);
        }
    }

    private static Task QuietAsync() => Task.Delay(Quiet);

    private static async Task WaitUntilAsync(Func<bool> done)
    {
        var start = Stopwatch.StartNew();
        while (!done() && start.Elapsed < WaitLimit)
            await Task.Delay(20);

        done().Should().BeTrue();
    }

    private sealed class LiveConnection : IAsyncDisposable
    {
        private LiveConnection(HubConnection connection) => Connection = connection;

        public HubConnection Connection { get; }
        public ConcurrentQueue<CreatedNote> Messages { get; } = new();
        public ConcurrentQueue<Guid> Updates { get; } = new();
        public ConcurrentQueue<ReadNote> Reads { get; } = new();
        public ConcurrentQueue<TypingNote> Typing { get; } = new();
        public ConcurrentQueue<PresenceNote> Presence { get; } = new();
        public ConcurrentQueue<ChatMessageDto> Legacy { get; } = new();

        public static LiveConnection Open(ChatApiApplicationFactory factory, Guid userId, string role, long? sessionVersion)
        {
            var token = JwtTokenHelper.GenerateToken(userId, role, sessionVersion);
            var baseAddress = factory.Server.BaseAddress ?? new Uri("http://localhost");
            var connection = new HubConnectionBuilder()
                .WithUrl(new Uri(baseAddress, "hubs/chat"), options =>
                {
                    options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                    options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                })
                .Build();
            var live = new LiveConnection(connection);
            connection.On<Guid, ConversationMessageDto>("MessageCreated", (id, message) => live.Messages.Enqueue(new CreatedNote(id, message)));
            connection.On<Guid>("ConversationUpdated", id => live.Updates.Enqueue(id));
            connection.On<Guid, string, long>("ReadUpTo", (id, side, seq) => live.Reads.Enqueue(new ReadNote(id, side, seq)));
            connection.On<Guid, string, string>("Typing", (id, side, name) => live.Typing.Enqueue(new TypingNote(id, side, name)));
            connection.On<string, bool, DateTime?>("Presence", (subject, online, seen) => live.Presence.Enqueue(new PresenceNote(subject, online, seen)));
            connection.On<ChatMessageDto>("MessageReceived", message => live.Legacy.Enqueue(message));
            return live;
        }

        private bool _disposed;

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
                return;

            _disposed = true;
            if (Connection.State != HubConnectionState.Disconnected)
                await Connection.StopAsync();
            await Connection.DisposeAsync();
        }
    }

    private sealed record CreatedNote(Guid ConversationId, ConversationMessageDto Message);
    private sealed record ReadNote(Guid ConversationId, string Side, long Seq);
    private sealed record TypingNote(Guid ConversationId, string Side, string AuthorName);
    private sealed record PresenceNote(string Subject, bool Online, DateTime? LastSeenAt);
}
