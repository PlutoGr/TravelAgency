using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.Application.Access;

/// <summary>
/// Единственная проверка доступа к чату клиента с агентством.
/// Клиент только свой чат, менеджер и админ любой чат, иначе отказ.
/// Список и обращение к чату клиента по его идентификатору доступны только сотрудникам.
/// </summary>
public static class ChatAccessPolicy
{
    public static bool CanRead(string? role, Guid userId, Guid conversationClientId) =>
        Allows(role, userId, conversationClientId);

    public static bool CanWrite(string? role, Guid userId, Guid conversationClientId) =>
        Allows(role, userId, conversationClientId);

    public static bool CanManageConversations(string? role) =>
        role is AppRoles.Manager or AppRoles.Admin;

    public static bool IsClient(string? role) => role == AppRoles.Client;

    private static bool Allows(string? role, Guid userId, Guid conversationClientId)
    {
        if (userId == Guid.Empty || conversationClientId == Guid.Empty)
            return false;

        if (role is AppRoles.Manager or AppRoles.Admin)
            return true;

        if (role == AppRoles.Client)
            return userId == conversationClientId;

        return false;
    }
}
