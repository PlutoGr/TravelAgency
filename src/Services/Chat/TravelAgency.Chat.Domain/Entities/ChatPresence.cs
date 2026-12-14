namespace TravelAgency.Chat.Domain.Entities;

/// <summary>Последний визит пользователя. Запись появится вместе со статусом «в сети».</summary>
public class ChatPresence
{
    public Guid UserId { get; private set; }
    public DateTime LastSeenAt { get; private set; }

    private ChatPresence() { }
}
