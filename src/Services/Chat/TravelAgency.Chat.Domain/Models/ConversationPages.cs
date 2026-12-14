using TravelAgency.Chat.Domain.Entities;

namespace TravelAgency.Chat.Domain.Models;

public sealed record ConversationListPage(IReadOnlyList<ChatConversation> Items, bool HasMore);

public sealed record MessageWindow(
    long? BeforeSeq,
    long? AfterSeq,
    long? AroundSeq,
    int Limit,
    Guid? BookingId,
    bool WithoutBooking);

public sealed record MessageListPage(
    IReadOnlyList<ChatMessage> Items,
    bool HasMoreBefore,
    bool HasMoreAfter);
