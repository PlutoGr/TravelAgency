using System.Net;
using FluentAssertions;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Shared.Contracts.Authorization;
using TravelAgency.Shared.Contracts.Media;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Conversations;

[Collection("Chat API")]
public sealed class ChatSearchConversationTests : ChatSearchTestBase
{
    public ChatSearchConversationTests(ChatApiFixture fixture) : base(fixture) { }

    [Fact]
    public async Task Tk05_PartialWord_ReturnsSeqsAscending()
    {
        var clientId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var chatId = await Say(clientId, "К1", "Договор на тур в Турцию");
        await Say(clientId, "К1", "Оплата получена");
        await Say(clientId, "К1", "турция, жарко");

        var found = await Search(staffId, AppRoles.Manager, chatId, "турц");

        found.Seqs.Should().Equal(1L, 3L);
        found.Total.Should().Be(2);
    }

    [Fact]
    public async Task Tk06_MiddleOfWordAndPhrase_FindTheSameMessage()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "К1", "Договор на тур в Турцию");
        await Say(clientId, "К1", "Оплата получена");
        await Say(clientId, "К1", "турция, жарко");

        var middle = await Search(Guid.NewGuid(), AppRoles.Manager, chatId, "оговор");
        var phrase = await Search(Guid.NewGuid(), AppRoles.Manager, chatId, "Договор на тур");

        middle.Seqs.Should().Equal(1L);
        phrase.Seqs.Should().Equal(1L);
    }

    [Fact]
    public async Task Tk07_CaseDoesNotMatter_ForCyrillicAndLatin()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "К", "Привет, ВАЛЮТА");
        await Say(clientId, "К", "Invoice_Final");
        var staffId = Guid.NewGuid();

        foreach (var query in new[] { "привет", "ПРИВЕТ", "валюта" })
            (await Search(staffId, AppRoles.Manager, chatId, query)).Seqs.Should().Equal(1L);

        foreach (var query in new[] { "invoice", "FINAL" })
            (await Search(staffId, AppRoles.Manager, chatId, query)).Seqs.Should().Equal(2L);
    }

    [Fact]
    public async Task Tk08_Substring_IsNotABagOfWords()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "К", "Hotel Анталья 5 звёзд");
        var staffId = Guid.NewGuid();

        (await Search(staffId, AppRoles.Manager, chatId, "hotel анталья")).Seqs.Should().Equal(1L);
        (await Search(staffId, AppRoles.Manager, chatId, "анталья hotel")).Seqs.Should().BeEmpty();
    }

    [Fact]
    public async Task Tk09_FileName_IsFoundWithoutMessageText()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "К", "", attachments: [File("Паспорт_Иванов.pdf")]);
        var staffId = Guid.NewGuid();

        foreach (var query in new[] { "паспорт", ".PDF", "иванов" })
            (await Search(staffId, AppRoles.Manager, chatId, query)).Seqs.Should().Equal(1L);
    }

    [Fact]
    public async Task Tk10_TextAndFileName_CountOnce()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(
            clientId,
            "К",
            "скан паспорта",
            attachments: [File("паспорт.pdf")]);

        var found = await Search(Guid.NewGuid(), AppRoles.Manager, chatId, "паспорт");

        found.Seqs.Should().Equal(1L);
        found.Total.Should().Be(1);
    }

    [Fact]
    public async Task Tk11_TextAndFileName_AreNotGlued()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "К", "abc", attachments: [File("def.pdf")]);
        var staffId = Guid.NewGuid();

        (await Search(staffId, AppRoles.Manager, chatId, "c def")).Seqs.Should().BeEmpty();
        (await Search(staffId, AppRoles.Manager, chatId, "abc")).Seqs.Should().Equal(1L);
        (await Search(staffId, AppRoles.Manager, chatId, "def")).Seqs.Should().Equal(1L);
    }

    [Fact]
    public async Task Tk12_ThirdFileName_IsFound()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(
            clientId,
            "К",
            "",
            attachments: [File("а.pdf"), File("б.pdf"), File("договор-2.docx")]);

        (await Search(Guid.NewGuid(), AppRoles.Manager, chatId, "договор-2")).Seqs.Should().Equal(1L);
    }

    [Fact]
    public async Task Tk13_AuthorNameContentTypeAndSystemText_AreNotSearched()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var chatId = await Say(
            clientId,
            "Клиент",
            "ок",
            SenderRole.Manager,
            senderName: "Игорь Волков",
            senderId: managerId);
        await Say(clientId, "Клиент", "", attachments: [File("скан", contentType: "application/pdf")]);
        await Say(clientId, "Клиент", "Создана заявка", SenderRole.System, kind: MessageKind.System);
        var staffId = Guid.NewGuid();

        foreach (var query in new[] { "игорь", "pdf", "заявка" })
            (await Search(staffId, AppRoles.Manager, chatId, query)).Seqs.Should().BeEmpty();

        (await Search(staffId, AppRoles.Manager, chatId, "ок")).Seqs.Should().Equal(1L);
    }

    [Fact]
    public async Task Tk14_Wildcards_AreLiteral()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "К", "скидка 100%");
        await Say(clientId, "К", "файл_1");
        await Say(clientId, "К", "путь C:\\tmp");
        await Say(clientId, "К", "ab");
        await Say(clientId, "К", "a%b");
        var staffId = Guid.NewGuid();

        (await Search(staffId, AppRoles.Manager, chatId, "100%")).Seqs.Should().Equal(1L);
        (await Search(staffId, AppRoles.Manager, chatId, "%")).Seqs.Should().Equal(1L, 5L);
        (await Search(staffId, AppRoles.Manager, chatId, "_")).Seqs.Should().Equal(2L);
        (await Search(staffId, AppRoles.Manager, chatId, "\\")).Seqs.Should().Equal(3L);
        (await Search(staffId, AppRoles.Manager, chatId, "a%b")).Seqs.Should().Equal(5L);
    }

    [Fact]
    public async Task Tk15_Injection_DoesNotMatchAndLeavesMessages()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "К", "жив", attachments: [File("a.pdf")]);
        var staffId = Guid.NewGuid();

        foreach (var query in new[] { "';drop table chat_messages;--", "\"", "<script>" })
        {
            var found = await Search(staffId, AppRoles.Manager, chatId, query);
            found.Seqs.Should().BeEmpty();
            found.Total.Should().Be(0);
        }

        (await CountMessages(chatId)).Should().Be(1);
        (await Search(staffId, AppRoles.Manager, chatId, "жив")).Seqs.Should().Equal(1L);
    }

    [Fact]
    public async Task Tk16_MissingOrTooLongQuery_Is400_HundredIs200()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "К", "текст");
        var staffId = Guid.NewGuid();

        AssertProblem(await Get(staffId, AppRoles.Manager, SearchPath(chatId, null, withQuery: false)), HttpStatusCode.BadRequest);
        AssertProblem(await Get(staffId, AppRoles.Manager, SearchPath(chatId, string.Empty)), HttpStatusCode.BadRequest);
        AssertProblem(await Get(staffId, AppRoles.Manager, SearchPath(chatId, "  ")), HttpStatusCode.BadRequest);
        AssertProblem(await Get(staffId, AppRoles.Manager, SearchPath(chatId, new string('я', 101))), HttpStatusCode.BadRequest);

        var ok = await Search(staffId, AppRoles.Manager, chatId, new string('я', 100));
        ok.Total.Should().Be(0);
    }

    [Fact]
    public async Task Tk17_SingleCharacter_IsFound()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "К", "я");

        var found = await Search(Guid.NewGuid(), AppRoles.Manager, chatId, "я");

        found.Seqs.Should().Equal(1L);
        found.Total.Should().Be(1);
    }

    [Fact]
    public async Task Tk18_NoMatch_IsEmpty()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "К", "привет");

        var found = await Search(Guid.NewGuid(), AppRoles.Manager, chatId, "нет такого слова");

        found.Seqs.Should().BeEmpty();
        found.Total.Should().Be(0);
    }

    [Fact]
    public async Task Tk19_OnlyTheNewest500Seqs_AreReturned()
    {
        var clientId = Guid.NewGuid();
        Guid chatId = Guid.Empty;
        for (var number = 1; number <= 600; number++)
            chatId = await Say(clientId, "К", "тест " + number);

        var found = await Search(Guid.NewGuid(), AppRoles.Manager, chatId, "тест");

        found.Total.Should().Be(600);
        found.Seqs.Should().HaveCount(500);
        found.Seqs[0].Should().Be(101);
        found.Seqs[^1].Should().Be(600);
        found.Seqs.Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task Tk20_FoundSeq_IsInTheAroundWindow()
    {
        var clientId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var chatId = await Say(clientId, "К1", "Договор на тур в Турцию");
        await Say(clientId, "К1", "Оплата получена");
        await Say(clientId, "К1", "турция, жарко");
        var found = await Search(staffId, AppRoles.Manager, chatId, "турц");

        foreach (var seq in found.Seqs)
        {
            var page = await Messages(staffId, AppRoles.Manager, chatId, seq);
            page.Messages.Should().Contain(message => message.Seq == seq);
        }
    }

    [Fact]
    public async Task Tk21_BookingFilter_MatchesTheFeed()
    {
        var clientId = Guid.NewGuid();
        var booking1 = Guid.Parse("21000000-0000-0000-0000-000000000001");
        var booking2 = Guid.Parse("21000000-0000-0000-0000-000000000002");
        var chatId = await Say(clientId, "К", "слово", bookingId: booking1);
        await Say(clientId, "К", "слово", bookingId: booking2);
        await Say(clientId, "К", "слово");
        var staffId = Guid.NewGuid();

        (await Search(staffId, AppRoles.Manager, chatId, "слово", $"bookingId={booking1}")).Seqs.Should().Equal(1L);
        (await Search(staffId, AppRoles.Manager, chatId, "слово", $"bookingId={booking2}")).Seqs.Should().Equal(2L);
        (await Search(staffId, AppRoles.Manager, chatId, "слово", "withoutBooking=true")).Seqs.Should().Equal(3L);
        (await Search(staffId, AppRoles.Manager, chatId, "слово")).Seqs.Should().Equal(1L, 2L, 3L);
        AssertProblem(
            await Get(staffId, AppRoles.Manager, SearchPath(chatId, "слово", $"bookingId={booking1}&withoutBooking=true")),
            HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk22_Client_SearchesOnlyOwnChat()
    {
        var client1 = Guid.NewGuid();
        var client2 = Guid.NewGuid();
        var own = await Say(client1, "К1", "тур один");
        await Say(client1, "К1", "ещё тур");
        await Say(client2, "К2", "тур чужой");

        var found = await Search(client1, AppRoles.Client, own, "тур");

        found.Seqs.Should().Equal(1L, 2L);
        found.Total.Should().Be(2);
    }

    [Fact]
    public async Task Tk23_Client_CannotSearchAnotherChat()
    {
        var client1 = Guid.NewGuid();
        var client2 = Guid.NewGuid();
        await Say(client1, "К1", "тур");
        var other = await Say(client2, "К2", "тур");
        var before = await CountMessages(other);

        var response = await Get(client1, AppRoles.Client, SearchPath(other, "тур"));

        AssertProblem(response, HttpStatusCode.Forbidden);
        (await CountMessages(other)).Should().Be(before);
    }

    [Fact]
    public async Task Tk24_Staff_CanSearchAChatOutsideMine()
    {
        var clientId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var chatId = await Say(clientId, "К1", "тур");
        StubManagerClients(managerId, []);
        StubManagerClients(adminId, []);

        (await Search(managerId, AppRoles.Manager, chatId, "тур")).Seqs.Should().Equal(1L);
        (await Search(adminId, AppRoles.Admin, chatId, "тур")).Seqs.Should().Equal(1L);
    }

    [Fact]
    public async Task Tk25_MissingChat_Is404ForStaffAnd403ForClient()
    {
        var missing = Guid.NewGuid();
        AssertProblem(
            await Get(Guid.NewGuid(), AppRoles.Manager, SearchPath(missing, "тур")),
            HttpStatusCode.NotFound);
        AssertProblem(
            await Get(Guid.NewGuid(), AppRoles.Client, SearchPath(missing, "тур")),
            HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Tk26_NoTokenIs401_UnknownRoleIs403()
    {
        using var anonymous = CreateAnonymousClient();
        var missing = Guid.NewGuid();
        (await Send(anonymous, SearchPath(missing, "тур"))).Status.Should().Be(HttpStatusCode.Unauthorized);
        (await Send(anonymous, ListPath("all", 100, null, "тур", true))).Status.Should().Be(HttpStatusCode.Unauthorized);

        var guest = Guid.NewGuid();
        (await Get(guest, "Guest", SearchPath(missing, "тур"))).Status.Should().Be(HttpStatusCode.Forbidden);
        (await Get(guest, "Guest", ListPath("all", 100, null, "тур", true))).Status.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Tk27_SearchDoesNotMixOtherChats()
    {
        var client1 = Guid.NewGuid();
        var client2 = Guid.NewGuid();
        var chat1 = await Say(client1, "К1", "путёвка альфа");
        await Say(client1, "К1", "путёвка бета");
        await Say(client2, "К2", "путёвка чужая");

        var found = await Search(Guid.NewGuid(), AppRoles.Manager, chat1, "путёвка");

        found.Seqs.Should().Equal(1L, 2L);
        found.Total.Should().Be(2);
    }

    [Fact]
    public async Task Tk28_BlockedFileName_IsHidden_PendingAndCleanAreNot()
    {
        var clientId = Guid.NewGuid();
        var cleanId = Guid.NewGuid();
        var pendingId = Guid.NewGuid();
        var blockedId = Guid.NewGuid();
        var chatId = await Say(clientId, "К", "", attachments: [File("чистый.pdf", cleanId)]);
        await Say(clientId, "К", "", attachments: [File("ждёт.pdf", pendingId)]);
        await Say(clientId, "К", "", attachments: [File("опасный.pdf", blockedId)]);
        StubScans(
            Scan(cleanId, "чистый.pdf", MediaScanStatuses.Clean),
            Scan(pendingId, "ждёт.pdf", MediaScanStatuses.Pending),
            Scan(blockedId, "опасный.pdf", MediaScanStatuses.Blocked));
        var staffId = Guid.NewGuid();

        (await Search(staffId, AppRoles.Manager, chatId, "чистый")).Seqs.Should().Equal(1L);
        (await Search(staffId, AppRoles.Manager, chatId, "ждёт")).Seqs.Should().Equal(2L);
        (await Search(staffId, AppRoles.Manager, chatId, "опасный")).Seqs.Should().BeEmpty();
    }

    [Fact]
    public async Task Tk29_MediaDown_UsesStoredFileName()
    {
        var clientId = Guid.NewGuid();
        var chatId = await Say(clientId, "К", "", attachments: [File("акт.pdf")]);
        StubMediaDown();

        var found = await Search(Guid.NewGuid(), AppRoles.Manager, chatId, "акт");

        found.Seqs.Should().Equal(1L);
        found.Total.Should().Be(1);
    }

    [Fact]
    public async Task Tk44_NewMessage_IsFoundWithoutReindex()
    {
        var clientId = Guid.NewGuid();
        var sent = await SendOwn(clientId, "Клиент", "новая виза", "visa-1");

        var found = await Search(clientId, AppRoles.Client, sent.ConversationId, "виза");

        found.Seqs.Should().Equal(sent.Seq);
        found.Total.Should().Be(1);
    }
}
