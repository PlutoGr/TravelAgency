using System.Net;
using FluentAssertions;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Shared.Contracts.Authorization;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Conversations;

[Collection("Chat API")]
public sealed class ChatSearchListTests : ChatSearchTestBase
{
    public ChatSearchListTests(ChatApiFixture fixture) : base(fixture) { }

    [Fact]
    public async Task Tk30_List_MatchesClientNameSubstring_AndDoesNotFoldYo()
    {
        var ivan = Guid.NewGuid();
        var maria = Guid.NewGuid();
        var pyotr = Guid.NewGuid();
        await Say(ivan, "Иван Петров", "добрый день");
        AdvanceMinutes();
        await Say(pyotr, "Пётр Сидоров", "здравствуйте");
        AdvanceMinutes();
        await Say(maria, "Мария Иванова", "привет");
        var staffId = Guid.NewGuid();

        var byIvan = await List(staffId, "all", "иван", withQuery: true);
        byIvan.Items.Select(item => item.ClientName).Should().Equal("Мария Иванова", "Иван Петров");

        var byPetr = await List(staffId, "all", "ПЕТР", withQuery: true);
        byPetr.Items.Select(item => item.ClientName).Should().Equal("Иван Петров");
    }

    [Fact]
    public async Task Tk31_List_KeepsLastMessageText()
    {
        var clientId = Guid.NewGuid();
        await Say(clientId, "К", "виза");
        AdvanceMinutes();
        await Say(clientId, "К", "спасибо");

        var list = await List(Guid.NewGuid(), "all", "виза", withQuery: true);

        list.Items.Should().ContainSingle();
        list.Items[0].ClientId.Should().Be(clientId);
        list.Items[0].LastMessageText.Should().Be("спасибо");
    }

    [Fact]
    public async Task Tk32_List_IgnoresFileNames_SearchDoesNot()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "Клиент", "", attachments: [File("виза.pdf")]);
        var staffId = Guid.NewGuid();

        var list = await List(staffId, "all", "виза", withQuery: true);
        list.Items.Should().NotContain(item => item.ClientId == clientId);

        (await Search(staffId, AppRoles.Manager, chatId, "виза")).Seqs.Should().Equal(1L);
    }

    [Fact]
    public async Task Tk33_List_IgnoresSystemMessages()
    {
        var clientId = Guid.NewGuid();
        await Say(clientId, "Клиент", "спасибо");
        await Say(clientId, "Клиент", "Создана заявка", SenderRole.System, kind: MessageKind.System);

        var list = await List(Guid.NewGuid(), "all", "создана", withQuery: true);

        list.Items.Should().NotContain(item => item.ClientId == clientId);
    }

    [Fact]
    public async Task Tk34_MineAndAll_StayInsideTheTab()
    {
        var client1 = Guid.NewGuid();
        var client2 = Guid.NewGuid();
        var client3 = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await Say(client3, "К3", "сочи далеко");
        AdvanceMinutes();
        await Say(client2, "К2", "сочи море");
        AdvanceMinutes();
        await Say(client1, "К1", "сочи центр");
        StubManagerClients(managerId, [client1, client2]);

        var mine = await List(managerId, "mine", "сочи", withQuery: true);
        var all = await List(managerId, "all", "сочи", withQuery: true);

        mine.Items.Select(item => item.ClientId).Should().Equal(client1, client2);
        all.Items.Select(item => item.ClientId).Should().Equal(client1, client2, client3);
    }

    [Fact]
    public async Task Tk35_MineWithoutClients_IsEmpty()
    {
        var managerId = Guid.NewGuid();
        await Say(Guid.NewGuid(), "К", "любое слово");
        StubManagerClients(managerId, []);

        var list = await List(managerId, "mine", "любое", withQuery: true);

        list.Items.Should().BeEmpty();
        list.NextCursor.Should().BeNull();
    }

    [Fact]
    public async Task Tk36_AdminMine_IsOnlyOwnBookings()
    {
        var adminId = Guid.NewGuid();
        var client1 = Guid.NewGuid();
        var client2 = Guid.NewGuid();
        await Say(client1, "К1", "сочи один");
        AdvanceMinutes();
        await Say(client2, "К2", "сочи два");
        StubManagerClients(adminId, []);

        var all = await List(adminId, "all", "сочи", withQuery: true, role: AppRoles.Admin);
        var mine = await List(adminId, "mine", "сочи", withQuery: true, role: AppRoles.Admin);

        all.Items.Select(item => item.ClientId).Should().Equal(client2, client1);
        mine.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Tk37_BlankQuery_IsTheSameList()
    {
        var staffId = Guid.NewGuid();
        await Say(Guid.NewGuid(), "К1", "один");
        AdvanceMinutes();
        await Say(Guid.NewGuid(), "К2", "два");
        AdvanceMinutes();
        await Say(Guid.NewGuid(), "К3", "три");

        var plain = await List(staffId, "all");
        var empty = await List(staffId, "all", string.Empty, withQuery: true);
        var spaces = await List(staffId, "all", " ", withQuery: true);

        var ids = plain.Items.Select(item => item.Id).ToArray();
        empty.Items.Select(item => item.Id).Should().Equal(ids);
        spaces.Items.Select(item => item.Id).Should().Equal(ids);
        ids.Should().HaveCount(3);
    }

    [Fact]
    public async Task Tk38_CursorAndLimit_FollowTheUnfilteredOrder()
    {
        var staffId = Guid.NewGuid();
        const string token = "xq434page";
        var match = new[] { false, true, true, false, true, true, true };
        foreach (var isMatch in match)
        {
            AdvanceMinutes();
            await Say(Guid.NewGuid(), "К", isMatch ? token : "тихо");
        }

        var plain = await List(staffId, "all");
        var expected = plain.Items
            .Where(item => item.LastMessageText.Contains(token, StringComparison.Ordinal))
            .Select(item => item.Id)
            .ToArray();
        expected.Should().HaveCount(5);

        var first = await List(staffId, "all", token, withQuery: true, limit: 2);
        var second = await List(staffId, "all", token, withQuery: true, limit: 2, cursor: first.NextCursor);
        var third = await List(staffId, "all", token, withQuery: true, limit: 2, cursor: second.NextCursor);
        first.Items.Should().HaveCount(2);
        second.Items.Should().HaveCount(2);
        third.Items.Should().HaveCount(1);
        third.NextCursor.Should().BeNull();
        first.Items.Concat(second.Items).Concat(third.Items).Select(item => item.Id).Should().Equal(expected);

        for (var index = 0; index < 101; index++)
        {
            AdvanceMinutes();
            await Say(Guid.NewGuid(), "К", "xq434beta");
        }

        var capped = await List(staffId, "all", "xq434beta", withQuery: true, limit: 1000);
        var hundred = await List(staffId, "all", "xq434beta", withQuery: true, limit: 100);
        capped.Items.Should().HaveCount(100);
        capped.NextCursor.Should().NotBeNullOrEmpty();
        capped.Items.Select(item => item.Id).Should().Equal(hundred.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task Tk39_BadCursorAndLongQuery_Are400()
    {
        var staffId = Guid.NewGuid();
        await Say(Guid.NewGuid(), "К", "текст");

        AssertProblem(
            await Get(staffId, AppRoles.Manager, ListPath("all", 100, "мусор", "текст", true)),
            HttpStatusCode.BadRequest);
        AssertProblem(
            await Get(staffId, AppRoles.Manager, ListPath("all", 100, null, new string('я', 101), true)),
            HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk40_ChatMatchedByNameAndText_AppearsOnce()
    {
        var clientId = Guid.NewGuid();
        await Say(clientId, "Анна Тур", "тур туда");
        await Say(clientId, "Анна Тур", "и тур обратно");

        var list = await List(Guid.NewGuid(), "all", "тур", withQuery: true);

        list.Items.Should().ContainSingle();
        list.Items[0].ClientId.Should().Be(clientId);
    }

    [Fact]
    public async Task Tk41_ListWildcards_AreLiteral()
    {
        var percent = Guid.NewGuid();
        await Say(Guid.NewGuid(), "Альфа", "альфа");
        AdvanceMinutes();
        await Say(percent, "Бета", "50% скидка");
        AdvanceMinutes();
        await Say(Guid.NewGuid(), "Гамма", "гамма");
        var staffId = Guid.NewGuid();

        var byPercent = await List(staffId, "all", "%", withQuery: true);
        byPercent.Items.Select(item => item.ClientId).Should().Equal(percent);

        (await List(staffId, "all", "_", withQuery: true)).Items.Should().BeEmpty();
        (await List(staffId, "all", "'", withQuery: true)).Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Tk42_Client_CannotList()
    {
        var clientId = Guid.NewGuid();
        await Say(clientId, "К", "тур");

        AssertProblem(
            await Get(clientId, AppRoles.Client, ListPath("all", 100, null, "тур", true)),
            HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Tk43_BookingDown_MineIs503()
    {
        var managerId = Guid.NewGuid();
        await Say(Guid.NewGuid(), "К", "любое");
        StubBookingUnavailable();

        var result = await Get(managerId, AppRoles.Manager, ListPath("mine", 100, null, "любое", true));

        result.Status.Should().Be(HttpStatusCode.ServiceUnavailable, result.Body);
    }
}
