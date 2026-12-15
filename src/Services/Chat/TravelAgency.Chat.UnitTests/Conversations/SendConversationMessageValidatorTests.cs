using FluentAssertions;
using TravelAgency.Chat.Application.Features.Conversations;

namespace TravelAgency.Chat.UnitTests.Conversations;

public class SendConversationMessageValidatorTests
{
    private readonly SendConversationMessageCommandValidator _validator = new();

    [Fact]
    public void AttachmentOnly_IsValid()
    {
        var result = _validator.Validate(Command(text: "", attachmentId: Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void EmptyTextAndNoAttachments_IsRejected()
    {
        var result = _validator.Validate(Command(text: "  ", attachmentId: null));

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void TextLongerThanTheLimit_IsRejected_EvenWithAnAttachment()
    {
        var result = _validator.Validate(Command(
            text: new string('а', SendConversationMessageCommandValidator.MaxTextLength + 1),
            attachmentId: Guid.NewGuid()));

        result.IsValid.Should().BeFalse();
    }

    private static SendConversationMessageCommand Command(string? text, Guid? attachmentId) =>
        new(
            ConversationSendTarget.Own,
            null,
            null,
            "client-1",
            text,
            null,
            attachmentId is Guid id ? [id] : null);
}
