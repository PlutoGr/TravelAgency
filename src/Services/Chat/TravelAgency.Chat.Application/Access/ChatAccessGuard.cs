using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.Exceptions;

namespace TravelAgency.Chat.Application.Access;

/// <summary>Считает картину клиента и применяет ChatAccessPolicy.</summary>
public sealed class ChatAccessGuard(ConversationSupport support)
{
    public const string ForbiddenText = "Нет доступа к этому чату.";

    public async Task EnsureCanReadAsync(
        string? role,
        Guid userId,
        IReadOnlyList<string>? rights,
        Guid clientId,
        CancellationToken ct)
    {
        if (!await CanAccessAsync(role, userId, rights, clientId, ct))
            throw new ForbiddenException(ForbiddenText);
    }

    public Task EnsureCanWriteAsync(
        string? role,
        Guid userId,
        IReadOnlyList<string>? rights,
        Guid clientId,
        CancellationToken ct) =>
        EnsureCanReadAsync(role, userId, rights, clientId, ct);

    public async Task<bool> CanAccessAsync(
        string? role,
        Guid userId,
        IReadOnlyList<string>? rights,
        Guid clientId,
        CancellationToken ct)
    {
        if (ChatAccessPolicy.IsClient(role) || ChatAccessPolicy.SeesAllChats(role, rights))
            return ChatAccessPolicy.CanRead(role, userId, clientId, rights, ChatClientRelation.Foreign);

        if (!ChatAccessPolicy.NeedsClientPicture(role, rights))
            return false;

        var relation = await support.RelateAsync(userId, clientId, ct);
        return ChatAccessPolicy.CanRead(role, userId, clientId, rights, relation);
    }

    public Task<IReadOnlyList<Guid>> FreeClientIdsAsync(
        IReadOnlyCollection<Guid> clientIds,
        IReadOnlyCollection<Guid> ownClientIds,
        CancellationToken ct) =>
        support.FreeClientIdsAsync(clientIds, ownClientIds, ct);
}
