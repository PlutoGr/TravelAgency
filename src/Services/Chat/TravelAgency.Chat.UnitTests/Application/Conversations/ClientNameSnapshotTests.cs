using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.UnitTests.Application.Conversations;

public class ClientNameSnapshotTests
{
    [Fact]
    public async Task Tk19_LongIdentityName_IsClampedForSnapshotAndSender()
    {
        ChatMessage.MaxSenderNameLength.Should().Be(ChatConversation.MaxClientNameLength);

        var author = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1");
        var longName = new string('Я', 300);
        var identity = Substitute.For<IIdentityGrpcClient>();
        var booking = Substitute.For<IBookingGrpcClient>();
        var conversations = Substitute.For<IChatConversationRepository>();
        identity
            .GetUsersAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(IdentityUsersLookup.Ok(
            [
                new IdentityUserLookup(IdentityLookupStatus.Found, author, longName, AppRoles.Client)
            ])));

        var support = new ConversationSupport(booking, identity, conversations);
        var (sender, client) = await support.RequireNewMessageNamesAsync(
            author,
            author,
            requireClientAccount: false,
            existingClientName: null,
            CancellationToken.None);

        var expected = longName[..ChatConversation.MaxClientNameLength];
        sender.Should().Be(expected);
        client.Should().Be(expected);
        sender.Length.Should().Be(ChatMessage.MaxSenderNameLength);
        client.Length.Should().Be(ChatConversation.MaxClientNameLength);
    }
}
