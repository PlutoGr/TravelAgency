namespace TravelAgency.Chat.API.Hubs;

public enum ChatConnectionKind
{
    Client,
    Staff,
    Other
}

/// <summary>
/// Переход присутствия. Пустое событие не создаётся: метод реестра возвращает null.
/// </summary>
public sealed record ChatConnectionChange(
    long Sequence,
    Guid UserId,
    ChatConnectionKind Kind,
    bool NotifyUser,
    bool UserOnline,
    bool AgencyEdge,
    bool AgencyOnline,
    bool RecordVisit,
    DateTime? LastSeenAt);
