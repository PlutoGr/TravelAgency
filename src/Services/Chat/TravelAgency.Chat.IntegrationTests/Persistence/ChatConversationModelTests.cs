using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Chat.Infrastructure.Persistence;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Persistence;

[Collection("Chat API")]
public class ChatConversationModelTests
{
    private readonly ChatApiFixture _fixture;

    public ChatConversationModelTests(ChatApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Tk2_FirstMessage_CreatesConversationWithSeq1()
    {
        var clientId = Guid.NewGuid();

        var message = await Append(Draft(clientId, "client-a", "первое"));

        message.Seq.Should().Be(1);
        var conversation = await LoadConversation(clientId);
        conversation.LastSeq.Should().Be(1);
        conversation.ClientId.Should().Be(clientId);
        (await CountMessages(conversation.Id)).Should().Be(1);
    }

    [Fact]
    public async Task Tk3_NextMessages_GetSequentialNumbersWithoutGaps()
    {
        var clientId = Guid.NewGuid();
        await Append(Draft(clientId, "client-a", "первое"));

        var second = await Append(Draft(clientId, "client-a", "второе"));
        var third = await Append(Draft(clientId, "client-a", "третье"));

        second.Seq.Should().Be(2);
        third.Seq.Should().Be(3);
        (await LoadConversation(clientId)).LastSeq.Should().Be(3);
    }

    [Fact]
    public async Task Tk4_ConcurrentAppends_SaveBothWithDistinctSeq()
    {
        var clientId = Guid.NewGuid();
        await Append(Draft(clientId, "client-a", "уже есть"));

        var first = Append(Draft(clientId, "client-a", "параллельно-1"));
        var second = Append(Draft(clientId, "manager-b", "параллельно-2", senderRole: SenderRole.Manager));
        var saved = await Task.WhenAll(first, second);

        saved.Select(m => m.Seq).Should().OnlyHaveUniqueItems();
        saved.Should().OnlyContain(m => m.Seq == 2 || m.Seq == 3);
        var conversation = await LoadConversation(clientId);
        conversation.LastSeq.Should().Be(3);
        (await CountMessages(conversation.Id)).Should().Be(3);
    }

    [Fact]
    public async Task Tk5_SameClientMessageIdAndAuthor_ReturnsExistingAndDoesNotAdvanceSeq()
    {
        var clientId = Guid.NewGuid();
        var first = await Append(Draft(clientId, "client-a", "оригинал", clientMessageId: "X"));

        var repeat = await Append(Draft(clientId, "client-a", "повтор", clientMessageId: "X"));

        repeat.Id.Should().Be(first.Id);
        repeat.Seq.Should().Be(first.Seq);
        repeat.Text.Should().Be("оригинал");
        var conversation = await LoadConversation(clientId);
        conversation.LastSeq.Should().Be(1);
        (await CountMessages(conversation.Id)).Should().Be(1);
    }

    [Fact]
    public async Task Tk6_SameClientMessageIdDifferentAuthor_CreatesNextMessage()
    {
        var clientId = Guid.NewGuid();
        await Append(Draft(clientId, "author-a", "от А", clientMessageId: "X"));

        var other = await Append(Draft(clientId, "author-b", "от Б", clientMessageId: "X", senderRole: SenderRole.Manager));

        other.Seq.Should().Be(2);
        (await LoadConversation(clientId)).LastSeq.Should().Be(2);
        (await CountMessages((await LoadConversation(clientId)).Id)).Should().Be(2);
    }

    [Fact]
    public async Task Tk7_DuplicateEventKey_IsRejectedByUniqueConstraint()
    {
        var clientId = Guid.NewGuid();
        await Append(Draft(clientId, "system", "событие", eventKey: "K", senderRole: SenderRole.System));

        var act = async () => await Append(Draft(clientId, "system", "повтор события", eventKey: "K", senderRole: SenderRole.System));

        var error = await act.Should().ThrowAsync<DbUpdateException>();
        error.Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.ConstraintName.Should().Be("ux_chat_messages_event_key");
        var conversation = await LoadConversation(clientId);
        conversation.LastSeq.Should().Be(1);
        (await CountMessages(conversation.Id)).Should().Be(1);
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
        return await db.Conversations.SingleAsync(c => c.ClientId == clientId);
    }

    private async Task<int> CountMessages(Guid conversationId)
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.Messages.CountAsync(m => m.ConversationId == conversationId);
    }

    private static AppendChatMessage Draft(
        Guid clientId,
        string senderId,
        string text,
        string? clientMessageId = null,
        string? eventKey = null,
        SenderRole senderRole = SenderRole.Client) =>
        new(
            ClientId: clientId,
            ClientName: "Клиент",
            SenderId: senderId,
            SenderName: "Имя",
            SenderRole: senderRole,
            Text: text,
            ClientMessageId: clientMessageId,
            EventKey: eventKey);
}
