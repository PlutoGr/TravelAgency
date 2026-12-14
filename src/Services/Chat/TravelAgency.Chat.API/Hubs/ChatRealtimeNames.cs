namespace TravelAgency.Chat.API.Hubs;

/// <summary>
/// Имена групп и аргументов хаба. Реестр и группы живут в памяти одного экземпляра Chat:
/// подложка SignalR на Redis не подключается, пока экземпляр один.
/// </summary>
public static class ChatRealtimeNames
{
    public const string Staff = "staff";
    public const string Clients = "clients";
    public const string Agency = "agency";
    public const string ClientSide = "client";
    public const string MessageCreated = "MessageCreated";
    public const string MessageReceived = "MessageReceived";
    public const string ReadUpTo = "ReadUpTo";
    public const string Typing = "Typing";
    public const string Presence = "Presence";
    public const string ConversationUpdated = "ConversationUpdated";

    public static string User(Guid userId) => $"user:{userId:D}";

    public static string Conversation(Guid conversationId) => $"conversation:{conversationId:D}";

    public static string Booking(Guid bookingId) => $"booking_{bookingId:D}";
}
