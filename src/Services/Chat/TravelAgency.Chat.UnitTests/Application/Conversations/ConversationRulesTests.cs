using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.UnitTests.Application.Conversations;

public class ConversationRulesTests
{
    private static readonly Guid ClientA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1");
    private static readonly Guid ClientB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb2");
    private static readonly Guid ManagerId = Guid.Parse("cccccccc-cccc-cccc-cccc-ccccccccccc3");
    private static readonly Guid AdminId = Guid.Parse("dddddddd-dddd-dddd-dddd-ddddddddddd4");
    private static readonly Guid UnknownId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeee5");

    [Fact]
    public void Tk01_ReadAndWrite_AllowOwnClientAndAnyStaffOnly()
    {
        var chatOfA = ClientA;

        Expect(AppRoles.Client, ClientA, chatOfA, [], ChatClientRelation.Own, allowed: true);
        Expect(AppRoles.Client, ClientB, chatOfA, [], ChatClientRelation.Own, allowed: false);
        Expect(AppRoles.Manager, ManagerId, chatOfA, [], ChatClientRelation.Own, allowed: true);
        Expect(AppRoles.Manager, ManagerId, chatOfA, [], ChatClientRelation.Free, allowed: true);
        Expect(AppRoles.Manager, ManagerId, chatOfA, [], ChatClientRelation.Foreign, allowed: false);
        Expect(AppRoles.Manager, ManagerId, chatOfA, [ManagerRights.OthersClients], ChatClientRelation.Foreign, allowed: true);
        Expect(AppRoles.Admin, AdminId, chatOfA, ManagerRights.All, ChatClientRelation.Foreign, allowed: true);
        Expect("Auditor", UnknownId, chatOfA, [], ChatClientRelation.Free, allowed: false);
        Expect(null, UnknownId, chatOfA, [], ChatClientRelation.Free, allowed: false);
    }

    [Fact]
    public void Tk13_HeaderManager_IsLatestActiveBookingWithAssignee()
    {
        var day = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        var manager1 = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var manager2 = Guid.Parse("10000000-0000-0000-0000-000000000002");
        var manager3 = Guid.Parse("10000000-0000-0000-0000-000000000003");
        var manager4 = Guid.Parse("10000000-0000-0000-0000-000000000004");
        var clientId = Guid.Parse("10000000-0000-0000-0000-0000000000aa");

        var bookings = new[]
        {
            Booking(clientId, "Cancelled", manager4, day.AddDays(5)),
            Booking(clientId, "Closed", manager1, day.AddDays(4)),
            Booking(clientId, "New", null, day.AddDays(3)),
            Booking(clientId, "InProgress", manager2, day.AddDays(2)),
            Booking(clientId, "Confirmed", manager3, day.AddDays(1))
        };

        ConversationHeaderSelector.SelectManagerId(bookings).Should().Be(manager2);
    }

    [Fact]
    public void Tk14_HeaderWithoutActiveManager_IsAgencyTitle()
    {
        var day = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc);
        var clientId = Guid.Parse("20000000-0000-0000-0000-0000000000aa");
        var managerId = Guid.Parse("20000000-0000-0000-0000-000000000001");

        ConversationHeaderSelector.SelectManagerId([]).Should().BeNull();
        ConversationHeaderSelector.Describe(null, null).Title.Should().Be(ConversationHeaderSelector.AgencyTitle);
        ConversationHeaderSelector.Describe(null, null).ManagerId.Should().BeNull();

        var inactive = new[]
        {
            Booking(clientId, "Closed", managerId, day),
            Booking(clientId, "Cancelled", managerId, day.AddDays(1)),
            Booking(clientId, "New", null, day.AddDays(2))
        };

        var selected = ConversationHeaderSelector.SelectManagerId(inactive);
        selected.Should().BeNull();
        var header = ConversationHeaderSelector.Describe(selected, null);
        header.Title.Should().Be("Турагентство");
        header.ManagerName.Should().BeNull();
    }

    [Fact]
    public void Tk29_ReadCursor_MovesOnlyForwardAndClampsToLastSeq()
    {
        var conversation = ChatConversation.Start(ClientA, "Клиент");
        for (var i = 0; i < 10; i++)
            conversation.NextSeq();

        var firstAt = new DateTime(2026, 3, 2, 8, 0, 0, DateTimeKind.Utc);
        var laterAt = new DateTime(2026, 3, 2, 9, 30, 0, DateTimeKind.Utc);
        var firstReader = Guid.Parse("30000000-0000-0000-0000-000000000001");
        var secondReader = Guid.Parse("30000000-0000-0000-0000-000000000002");

        conversation.AdvanceRead(ConversationReadSide.Agency, 5, firstReader, firstAt).Should().BeTrue();
        conversation.AgencyReadSeq.Should().Be(5);
        conversation.AgencyReadAt.Should().Be(firstAt);
        conversation.AgencyReadBy.Should().Be(firstReader);

        conversation.AdvanceRead(ConversationReadSide.Agency, 3, secondReader, laterAt).Should().BeFalse();
        conversation.AgencyReadSeq.Should().Be(5);
        conversation.AgencyReadAt.Should().Be(firstAt);
        conversation.AgencyReadBy.Should().Be(firstReader);

        conversation.AdvanceRead(ConversationReadSide.Agency, 5, secondReader, laterAt).Should().BeFalse();
        conversation.AgencyReadAt.Should().Be(firstAt);
        conversation.AgencyReadBy.Should().Be(firstReader);

        conversation.AdvanceRead(ConversationReadSide.Agency, 99, secondReader, laterAt).Should().BeTrue();
        conversation.AgencyReadSeq.Should().Be(10);
        conversation.AgencyReadAt.Should().Be(laterAt);
        conversation.AgencyReadBy.Should().Be(secondReader);
        conversation.ClientReadSeq.Should().Be(0);
        conversation.ClientReadAt.Should().BeNull();
    }

    [Fact]
    public void Tk39_MessageAndReadCursor_UseFakeTimeProvider()
    {
        var moment = new DateTimeOffset(2032, 7, 4, 5, 6, 7, TimeSpan.Zero);
        var clock = new FakeTimeProvider(moment);
        var reader = Guid.Parse("40000000-0000-0000-0000-000000000001");
        var conversation = ChatConversation.Start(ClientA, "Клиент");
        var seq = conversation.NextSeq();

        var message = ChatMessage.Create(
            conversation.Id,
            seq,
            ClientA.ToString(),
            "Клиент",
            SenderRole.Client,
            "текст",
            clock);
        conversation.NoteMessage(message.CreatedAt);
        var readAt = clock.GetUtcNow().UtcDateTime;
        conversation.AdvanceRead(ConversationReadSide.Client, seq, reader, readAt);

        message.CreatedAt.Should().Be(moment.UtcDateTime);
        message.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
        conversation.ClientReadAt.Should().Be(moment.UtcDateTime);
        conversation.LastMessageAt.Should().Be(moment.UtcDateTime);
        moment.UtcDateTime.Should().NotBe(default);
    }

    private static void Expect(
        string? role,
        Guid userId,
        Guid conversationClientId,
        IReadOnlyList<string> rights,
        ChatClientRelation relation,
        bool allowed)
    {
        ChatAccessPolicy.CanRead(role, userId, conversationClientId, rights, relation).Should().Be(allowed);
        ChatAccessPolicy.CanWrite(role, userId, conversationClientId, rights, relation).Should().Be(allowed);
    }

    private static ClientBookingSnapshot Booking(Guid clientId, string status, Guid? managerId, DateTime createdAt) =>
        new(Guid.NewGuid(), clientId, status, managerId, createdAt);

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
