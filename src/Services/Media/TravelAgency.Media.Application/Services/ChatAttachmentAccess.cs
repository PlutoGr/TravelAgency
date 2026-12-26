using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Media.Application.Services;

/// <summary>
/// Для вложения чата менеджер без others-clients дополнительно спрашивает Chat.
/// Владелец черновика, клиент чата, менеджер с правом 1 и администратор не меняются.
/// </summary>
public static class ChatAttachmentAccess
{
    public static bool NeedsChatCheck(MediaFile file, Guid userId, IReadOnlyList<string> roles, IReadOnlyList<string>? rights)
    {
        if (!MediaPurposes.IsChatAttachment(file.Purpose) || file.ChatClientId is not Guid)
            return false;
        if (MediaReadPolicy.IsOwner(file, userId))
            return false;
        if (file.ChatClientId == userId)
            return false;
        if (roles.Any(role => string.Equals(role, AppRoles.Admin, StringComparison.Ordinal)))
            return false;
        if (!roles.Any(role => string.Equals(role, AppRoles.Manager, StringComparison.Ordinal)))
            return false;
        return rights is null || !rights.Contains(ManagerRights.OthersClients);
    }

    public static bool NeedsUploadCheck(string? role, IReadOnlyList<string>? rights) =>
        string.Equals(role, AppRoles.Manager, StringComparison.Ordinal)
        && (rights is null || !rights.Contains(ManagerRights.OthersClients));
}
