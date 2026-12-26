using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.Application.Access;

/// <summary>
/// Единственная проверка доступа к чату клиента с агентством.
/// Клиент только свой чат. Менеджер без права 1: свой и свободный клиент.
/// Менеджер с others-clients и администратор: любой чат.
/// </summary>
public static class ChatAccessPolicy
{
    public static bool CanRead(
        string? role,
        Guid userId,
        Guid conversationClientId,
        IReadOnlyList<string>? rights = null,
        ChatClientRelation? relation = null) =>
        Allows(role, userId, conversationClientId, rights, relation);

    public static bool CanWrite(
        string? role,
        Guid userId,
        Guid conversationClientId,
        IReadOnlyList<string>? rights = null,
        ChatClientRelation? relation = null) =>
        Allows(role, userId, conversationClientId, rights, relation);

    public static bool CanManageConversations(string? role) =>
        role is AppRoles.Manager or AppRoles.Admin;

    public static bool IsClient(string? role) => role == AppRoles.Client;

    /// <summary>Администратор и менеджер с правом 1 видят все чаты без картины клиента.</summary>
    public static bool SeesAllChats(string? role, IReadOnlyList<string>? rights) =>
        role == AppRoles.Admin
        || (role == AppRoles.Manager && HasRight(rights, ManagerRights.OthersClients));

    public static bool NeedsClientPicture(string? role, IReadOnlyList<string>? rights) =>
        role == AppRoles.Manager && !HasRight(rights, ManagerRights.OthersClients);

    private static bool Allows(
        string? role,
        Guid userId,
        Guid conversationClientId,
        IReadOnlyList<string>? rights,
        ChatClientRelation? relation)
    {
        if (userId == Guid.Empty || conversationClientId == Guid.Empty)
            return false;

        if (role == AppRoles.Admin)
            return true;

        if (role == AppRoles.Manager)
        {
            if (HasRight(rights, ManagerRights.OthersClients))
                return true;

            return relation is ChatClientRelation.Own or ChatClientRelation.Free;
        }

        if (role == AppRoles.Client)
            return userId == conversationClientId;

        return false;
    }

    private static bool HasRight(IReadOnlyList<string>? rights, string code) =>
        rights is not null && rights.Contains(code);
}
