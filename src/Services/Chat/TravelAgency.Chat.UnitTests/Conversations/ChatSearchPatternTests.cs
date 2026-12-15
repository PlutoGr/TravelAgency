using TravelAgency.Chat.Application.Conversations;

namespace TravelAgency.Chat.UnitTests.Conversations;

public class ChatSearchPatternTests
{
    [Fact]
    public void Tk3_Prepare_TrimsAndEscapes_QuoteStaysInTheParameter()
    {
        var phrase = ChatSearchPattern.Prepare("  Договор  ");
        phrase.Parameter.Should().Be("%Договор%");
        phrase.Sql.Should().Be(ChatSearchPattern.Predicate);

        ChatSearchPattern.ToLikePattern("100%").Should().Be("%100\\%%");
        ChatSearchPattern.ToLikePattern("a_b").Should().Be("%a\\_b%");
        ChatSearchPattern.ToLikePattern("c\\d").Should().Be("%c\\\\d%");

        var quoted = ChatSearchPattern.Prepare("it's");
        quoted.Parameter.Should().Be("%it's%");
        quoted.Sql.Should().Be(ChatSearchPattern.Predicate);
        quoted.Sql.Should().NotContain("it's");
    }
}
