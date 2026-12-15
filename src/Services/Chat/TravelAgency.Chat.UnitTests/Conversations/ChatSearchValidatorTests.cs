using TravelAgency.Chat.Application.Features.Conversations;

namespace TravelAgency.Chat.UnitTests.Conversations;

public class ChatSearchValidatorTests
{
    private readonly ListConversationsQueryValidator _list = new();
    private readonly SearchConversationMessagesQueryValidator _search = new();

    [Fact]
    public void Tk1_ListQuery_AllowsBlankAnd100_Rejects101()
    {
        ValidList(null);
        ValidList(string.Empty);
        ValidList("   ");
        ValidList(new string('я', 100));
        _list.Validate(new ListConversationsQuery("all", null, null, new string('я', 101)))
            .IsValid.Should().BeFalse();
    }

    [Fact]
    public void Tk2_ConversationSearch_RejectsBlankTooLongAndConflictingFilters()
    {
        InvalidSearch(null);
        InvalidSearch(string.Empty);
        InvalidSearch("   ");
        InvalidSearch(new string('я', 101));
        InvalidSearch("я", bookingId: Guid.NewGuid(), withoutBooking: true);
        InvalidSearch("я", bookingId: Guid.Empty);

        ValidSearch("я");
        ValidSearch(new string('я', 100));
        ValidSearch("я", bookingId: Guid.NewGuid());
        ValidSearch("я", withoutBooking: true);
    }

    private void ValidList(string? query) =>
        _list.Validate(new ListConversationsQuery("all", null, null, query)).IsValid.Should().BeTrue();

    private void ValidSearch(string? query, Guid? bookingId = null, bool withoutBooking = false) =>
        _search.Validate(new SearchConversationMessagesQuery(Guid.NewGuid(), query, bookingId, withoutBooking))
            .IsValid.Should().BeTrue();

    private void InvalidSearch(string? query, Guid? bookingId = null, bool withoutBooking = false) =>
        _search.Validate(new SearchConversationMessagesQuery(Guid.NewGuid(), query, bookingId, withoutBooking))
            .IsValid.Should().BeFalse();
}
