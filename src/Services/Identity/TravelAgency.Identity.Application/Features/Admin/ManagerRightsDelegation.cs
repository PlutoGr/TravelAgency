using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.Application.Features.Admin;

/// <summary>
/// Границы решений 5, 6 и 7: кто какие коды может записать менеджеру.
/// </summary>
public static class ManagerRightsDelegation
{
    public static IReadOnlyList<string> Resolve(
        UserRole actorRole,
        IReadOnlyList<string> actorRights,
        Guid actorId,
        Guid targetId,
        UserRole targetRole,
        IReadOnlyList<string> currentCodes,
        IReadOnlyList<string>? requestedCodes)
    {
        if (requestedCodes is null)
            throw new BadRequestException(UserAdminText.RightsRequired);

        if (requestedCodes.Any(code =>
                string.IsNullOrWhiteSpace(code) || !ManagerRights.All.Contains(code.Trim(), StringComparer.Ordinal)))
            throw new BadRequestException(UserAdminText.UnknownRight);

        var requested = ManagerRights.Normalize(requestedCodes);
        var current = ManagerRights.Normalize(currentCodes);

        if (targetRole == UserRole.Admin)
            throw new BadRequestException(UserAdminText.AdminRightsFixed);

        if (actorId == targetId)
            throw new ForbiddenException(UserAdminText.SelfRights);

        if (targetRole != UserRole.Manager)
            throw new BadRequestException(UserAdminText.RightsOnlyForManager);

        if (actorRole == UserRole.Admin)
            return requested;

        var actor = ManagerRights.Normalize(actorRights);
        if (actorRole != UserRole.Manager || !actor.Contains(ManagerRights.ManageManagerRights))
            throw new ForbiddenException(UserAdminText.ActorNotAdmin);

        if (current.Contains(ManagerRights.ManageManagerRights))
            throw new ForbiddenException(UserAdminText.ActorNotAdmin);

        var granted = requested.Except(current, StringComparer.Ordinal).ToArray();
        var revoked = current.Except(requested, StringComparer.Ordinal).ToArray();
        if (granted.Contains(ManagerRights.ManageManagerRights) || revoked.Contains(ManagerRights.ManageManagerRights))
            throw new ForbiddenException(UserAdminText.ActorNotAdmin);

        if (granted.Concat(revoked).Any(code => !actor.Contains(code)))
            throw new ForbiddenException(UserAdminText.ActorNotAdmin);

        return requested;
    }

    public static bool IsSenior(IReadOnlyList<string> codes) =>
        ManagerRights.Normalize(codes).Contains(ManagerRights.ManageManagerRights);
}
