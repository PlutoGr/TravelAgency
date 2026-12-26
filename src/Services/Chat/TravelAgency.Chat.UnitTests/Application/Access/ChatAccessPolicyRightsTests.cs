using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.UnitTests.Application.Access;

public class ChatAccessPolicyRightsTests
{
    private static readonly Guid ClientId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1");
    private static readonly Guid OtherClientId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb2");
    private static readonly Guid ManagerA = Guid.Parse("cccccccc-cccc-cccc-cccc-ccccccccccc3");
    private static readonly Guid ManagerB = Guid.Parse("dddddddd-dddd-dddd-dddd-ddddddddddd4");
    private static readonly Guid AdminId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeee5");
    private static readonly Guid UnknownId = Guid.Parse("ffffffff-ffff-ffff-ffff-fffffffffff6");
    private static readonly IReadOnlyList<string> NoRights = [];
    private static readonly IReadOnlyList<string> Others = [ManagerRights.OthersClients];

    [Fact]
    public void Tk01_Matrix_ClientOwn_ManagerWithoutRightOwnAndFree_StaffWithRightAndAdminAny()
    {
        Expect(AppRoles.Client, ClientId, ClientId, NoRights, ChatClientRelation.Own, allowed: true);
        Expect(AppRoles.Client, OtherClientId, ClientId, NoRights, ChatClientRelation.Own, allowed: false);

        Expect(AppRoles.Manager, ManagerA, ClientId, NoRights, ChatClientRelation.Own, allowed: true);
        Expect(AppRoles.Manager, ManagerA, ClientId, NoRights, ChatClientRelation.Free, allowed: true);
        Expect(AppRoles.Manager, ManagerA, ClientId, NoRights, ChatClientRelation.Foreign, allowed: false);

        Expect(AppRoles.Manager, ManagerB, ClientId, Others, ChatClientRelation.Foreign, allowed: true);
        Expect(AppRoles.Admin, AdminId, ClientId, ManagerRights.All, ChatClientRelation.Foreign, allowed: true);
        Expect(AppRoles.Admin, AdminId, ClientId, NoRights, ChatClientRelation.Foreign, allowed: true);

        Expect("Auditor", UnknownId, ClientId, NoRights, ChatClientRelation.Free, allowed: false);
        Expect(null, UnknownId, ClientId, NoRights, ChatClientRelation.Free, allowed: false);
        Expect(AppRoles.Manager, Guid.Empty, ClientId, Others, ChatClientRelation.Free, allowed: false);
        Expect(AppRoles.Manager, ManagerA, Guid.Empty, Others, ChatClientRelation.Free, allowed: false);
        Expect(AppRoles.Client, Guid.Empty, ClientId, NoRights, ChatClientRelation.Own, allowed: false);
    }

    [Fact]
    public void Tk13_FreeClient_WhenNoActiveAssignedManager_OtherwiseForeign()
    {
        var created = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        var inactive = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var blocked = Guid.Parse("10000000-0000-0000-0000-000000000002");
        var active = Guid.Parse("10000000-0000-0000-0000-000000000003");

        ChatClientPicture.IsActiveManager(Summary(inactive, AppRoles.Client, blocked: false)).Should().BeFalse();
        ChatClientPicture.IsActiveManager(Summary(blocked, AppRoles.Manager, blocked: true)).Should().BeFalse();
        ChatClientPicture.IsActiveManager(Summary(active, AppRoles.Manager, blocked: false)).Should().BeTrue();

        ChatClientPicture.IsOwnClient(ManagerA, [Booking(ClientId, "Closed", ManagerA, created)]).Should().BeTrue();
        ChatClientPicture.IsOwnClient(ManagerA, [Booking(ClientId, "New", ManagerB, created)]).Should().BeFalse();

        ChatClientPicture.IsFreeClient([], new Dictionary<Guid, IdentityUserLookup>()).Should().BeTrue();
        ChatClientPicture.IsFreeClient(
            [Booking(ClientId, "New", null, created)],
            new Dictionary<Guid, IdentityUserLookup>()).Should().BeTrue();
        ChatClientPicture.IsFreeClient(
            [Booking(ClientId, "Closed", inactive, created)],
            Managers((inactive, AppRoles.Client, false))).Should().BeTrue();
        ChatClientPicture.IsFreeClient(
            [Booking(ClientId, "Cancelled", blocked, created)],
            Managers((blocked, AppRoles.Manager, true))).Should().BeTrue();
        ChatClientPicture.IsFreeClient(
            [Booking(ClientId, "Closed", active, created)],
            Managers((active, AppRoles.Manager, false))).Should().BeFalse();
        ChatClientPicture.IsFreeClient(
            [Booking(ClientId, "Cancelled", active, created)],
            Managers((active, AppRoles.Manager, false))).Should().BeFalse();

        ChatClientPicture.Relate(
            ManagerA,
            ownClients: [ClientId],
            [Booking(ClientId, "InProgress", ManagerA, created)],
            Managers((ManagerA, AppRoles.Manager, false))).Should().Be(ChatClientRelation.Own);
        ChatClientPicture.Relate(
            ManagerA,
            ownClients: [],
            [Booking(ClientId, "New", null, created)],
            new Dictionary<Guid, IdentityUserLookup>()).Should().Be(ChatClientRelation.Free);
        ChatClientPicture.Relate(
            ManagerA,
            ownClients: [],
            [Booking(ClientId, "Closed", active, created)],
            Managers((active, AppRoles.Manager, false))).Should().Be(ChatClientRelation.Foreign);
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

    private static IdentityUserLookup Summary(Guid id, string role, bool blocked) =>
        new(IdentityLookupStatus.Found, id, "Имя", role, blocked);

    private static Dictionary<Guid, IdentityUserLookup> Managers(params (Guid Id, string Role, bool Blocked)[] rows) =>
        rows.ToDictionary(row => row.Id, row => Summary(row.Id, row.Role, row.Blocked));
}
