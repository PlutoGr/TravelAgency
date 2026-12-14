using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Exceptions;

namespace TravelAgency.Chat.Domain.Entities;

/// <summary>Один чат клиента с агентством.</summary>
public class ChatConversation
{
    public const int MaxClientNameLength = 200;

    public Guid Id { get; private set; }
    public Guid ClientId { get; private set; }
    public string ClientName { get; private set; } = string.Empty;
    public long LastSeq { get; private set; }
    public DateTime? LastMessageAt { get; private set; }
    public long ClientReadSeq { get; private set; }
    public DateTime? ClientReadAt { get; private set; }
    public Guid? ClientReadBy { get; private set; }
    public long AgencyReadSeq { get; private set; }
    public DateTime? AgencyReadAt { get; private set; }
    public Guid? AgencyReadBy { get; private set; }

    private ChatConversation() { }

    public static ChatConversation Start(Guid clientId, string clientName)
    {
        if (clientId == Guid.Empty)
            throw new ChatDomainException("ClientId must not be empty.");

        return new ChatConversation
        {
            Id = Guid.NewGuid(),
            ClientId = clientId,
            ClientName = NormalizeName(clientName),
            LastSeq = 0,
            ClientReadSeq = 0,
            AgencyReadSeq = 0
        };
    }

    public long NextSeq()
    {
        if (LastSeq == long.MaxValue)
            throw new ChatDomainException("Sequence is exhausted.");

        LastSeq++;
        return LastSeq;
    }

    public void NoteMessage(DateTime createdAtUtc)
    {
        if (createdAtUtc.Kind != DateTimeKind.Utc)
            throw new ChatDomainException("Message time must be UTC.");

        LastMessageAt = createdAtUtc;
    }

    public void RememberClientName(string clientName)
    {
        if (!string.IsNullOrEmpty(ClientName) || string.IsNullOrWhiteSpace(clientName))
            return;

        ClientName = NormalizeName(clientName);
    }

    /// <summary>
    /// Сдвигает курсор своей стороны только вперёд. Выше последнего номера обрезается до него.
    /// Время и читатель пишутся только когда курсор реально сдвинулся.
    /// </summary>
    public bool AdvanceRead(ConversationReadSide side, long requestedSeq, Guid readerId, DateTime readAtUtc)
    {
        if (!Enum.IsDefined(side))
            throw new ChatDomainException("Неизвестная сторона прочтения.");

        if (readerId == Guid.Empty)
            throw new ChatDomainException("Читатель не задан.");

        if (readAtUtc.Kind != DateTimeKind.Utc)
            throw new ChatDomainException("Время прочтения должно быть UTC.");

        var current = side == ConversationReadSide.Agency ? AgencyReadSeq : ClientReadSeq;
        var target = requestedSeq > LastSeq ? LastSeq : requestedSeq;
        if (target <= current)
            return false;

        if (side == ConversationReadSide.Agency)
        {
            AgencyReadSeq = target;
            AgencyReadAt = readAtUtc;
            AgencyReadBy = readerId;
        }
        else
        {
            ClientReadSeq = target;
            ClientReadAt = readAtUtc;
            ClientReadBy = readerId;
        }

        return true;
    }

    private static string NormalizeName(string clientName)
    {
        if (clientName is null)
            throw new ChatDomainException("ClientName must not be null.");

        var name = clientName.Trim();
        if (name.Length > MaxClientNameLength)
            throw new ChatDomainException($"ClientName must not exceed {MaxClientNameLength} characters.");

        return name;
    }
}
