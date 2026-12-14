using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Exceptions;

namespace TravelAgency.Chat.UnitTests.Domain;

public class ChatMessageTests
{
    private static readonly DateTimeOffset FixedMoment = new(2026, 4, 2, 15, 30, 45, TimeSpan.Zero);
    private static readonly TimeProvider Clock = new FixedClock(FixedMoment);

    [Fact]
    public void Tk11_Create_UsesTimeProviderInstant()
    {
        var message = Create("текст");

        message.CreatedAt.Should().Be(FixedMoment.UtcDateTime);
        message.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void Tk12_Create_WithoutTextAndAttachments_ThrowsAndDoesNotProduceMessage()
    {
        var whitespace = () => Create("   ");
        var emptyWithNoFiles = () => Create(string.Empty, attachments: []);

        whitespace.Should().Throw<ChatDomainException>()
            .WithMessage("*Text or attachments*");
        emptyWithNoFiles.Should().Throw<ChatDomainException>()
            .WithMessage("*Text or attachments*");
    }

    [Fact]
    public void Tk13_Create_WithoutKindAndChannel_DefaultsToHumanSiteAndAllowsEmptyBooking()
    {
        var message = Create("привет");

        message.Kind.Should().Be(MessageKind.Human);
        message.Channel.Should().Be(MessageChannel.Site);
        message.BookingId.Should().BeNull();
    }

    private static ChatMessage Create(string text, IReadOnlyList<TravelAgency.Chat.Domain.ValueObjects.ChatAttachment>? attachments = null) =>
        ChatMessage.Create(
            Guid.NewGuid(),
            seq: 1,
            senderId: "sender",
            senderName: "Имя",
            senderRole: SenderRole.Client,
            text: text,
            clock: Clock,
            attachments: attachments);

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
