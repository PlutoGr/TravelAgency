using System.Security.Claims;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Shared.Infrastructure.Authorization;

/// <summary>
/// Администратор проходит по роли. Менеджер проходит, если в токене есть хотя бы один из кодов.
/// </summary>
public static class RightsAuthorization
{
    public static bool IsAdminOrHasAnyRight(ClaimsPrincipal user, params string[] codes)
    {
        if (user.IsInRole(AppRoles.Admin))
            return true;
        if (!user.IsInRole(AppRoles.Manager))
            return false;

        var rights = ManagerRights.ParseClaimValues(
            user.FindAll(ManagerRights.ClaimType).Select(claim => claim.Value));
        return codes.Any(rights.Contains);
    }
}
