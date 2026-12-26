using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.Features.Conversations;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.ValueObjects;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;
using TravelAgency.Shared.Contracts.Media;

namespace TravelAgency.Chat.UnitTests.Conversations;

public class SearchConversationMessagesHandlerTests
{
    private static readonly DateTimeOffset Moment = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Tk4_BlockedFileName_DoesNotCount_TextMatchDoes()
    {
        var clock = new FakeTimeProvider(Moment);
        var clientId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var blockedOnText = Guid.Parse("10000000-0000-0000-0000-000000000002");
        var blockedOnlyId = Guid.Parse("10000000-0000-0000-0000-000000000003");
        var conversation = ChatConversation.Start(clientId, "Клиент");
        var withText = Message(conversation.Id, 1, "отчёт", clock, File(blockedOnText));
        var blockedOnly = Message(conversation.Id, 2, "", clock, File(blockedOnlyId));

        var conversations = Substitute.For<IChatConversationRepository>();
        conversations.FindByIdAsync(conversation.Id, Arg.Any<CancellationToken>()).Returns(conversation);
        conversations
            .SearchHumanMessagesAsync(
                conversation.Id,
                Arg.Any<string>(),
                Arg.Any<Guid?>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var pattern = call.ArgAt<string>(1);
                IReadOnlyList<ChatMessage> rows = pattern.Contains("отч", StringComparison.OrdinalIgnoreCase)
                    ? [withText]
                    : [withText, blockedOnly];
                return rows;
            });

        var media = Substitute.For<IMediaGrpcClient>();
        media.GetFilesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(
            [
                Scan(blockedOnText, MediaScanStatuses.Blocked),
                Scan(blockedOnlyId, MediaScanStatuses.Blocked)
            ]);

        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.UserId.Returns(Guid.Parse("10000000-0000-0000-0000-000000000004"));
        currentUser.Role.Returns(AppRoles.Manager);

        currentUser.Rights.Returns([ManagerRights.OthersClients]);
        var support = new ConversationSupport(
            Substitute.For<IBookingGrpcClient>(),
            Substitute.For<IIdentityGrpcClient>(),
            conversations);
        var handler = new SearchConversationMessagesQueryHandler(
            currentUser,
            conversations,
            media,
            new ChatAccessGuard(support));

        var byFile = await handler.Handle(
            new SearchConversationMessagesQuery(conversation.Id, "секрет", null, false),
            CancellationToken.None);
        byFile.Seqs.Should().BeEmpty();
        byFile.Total.Should().Be(0);

        var byText = await handler.Handle(
            new SearchConversationMessagesQuery(conversation.Id, "отчёт", null, false),
            CancellationToken.None);
        byText.Seqs.Should().Equal(1L);
        byText.Total.Should().Be(1);
    }

    private static ChatMessage Message(
        Guid conversationId,
        long seq,
        string text,
        TimeProvider clock,
        ChatAttachment attachment) =>
        ChatMessage.Create(
            conversationId,
            seq,
            Guid.Parse("10000000-0000-0000-0000-000000000005").ToString(),
            "Автор",
            SenderRole.Client,
            text,
            clock,
            attachments: [attachment]);

    private static ChatAttachment File(Guid mediaId) =>
        ChatAttachment.Create(mediaId, "секрет.pdf", 10, "application/pdf", AttachmentKind.File);

    private static MediaFileRecord Scan(Guid id, string status) =>
        new(id, "owner", "application/pdf", "chat-attachment", status, null, "секрет.pdf", 10);

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
