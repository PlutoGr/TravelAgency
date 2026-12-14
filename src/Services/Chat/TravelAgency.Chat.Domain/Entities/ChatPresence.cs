using TravelAgency.Chat.Domain.Exceptions;

namespace TravelAgency.Chat.Domain.Entities;

/// <summary>
/// Последний визит. Признак сотрудника хранится здесь, чтобы время визита агентства
/// считалось из базы без запроса в Identity.
/// </summary>
public class ChatPresence
{
    public Guid UserId { get; private set; }
    public DateTime LastSeenAt { get; private set; }
    public bool IsStaff { get; private set; }

    private ChatPresence() { }

    public static ChatPresence Record(Guid userId, DateTime lastSeenAtUtc, bool isStaff)
    {
        if (userId == Guid.Empty)
            throw new ChatDomainException("UserId must not be empty.");

        return new ChatPresence
        {
            UserId = userId,
            LastSeenAt = RequireUtc(lastSeenAtUtc),
            IsStaff = isStaff
        };
    }

    public void Update(DateTime lastSeenAtUtc, bool isStaff)
    {
        LastSeenAt = RequireUtc(lastSeenAtUtc);
        IsStaff = isStaff;
    }

    private static DateTime RequireUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
            throw new ChatDomainException("Visit time must be UTC.");

        return value;
    }
}
