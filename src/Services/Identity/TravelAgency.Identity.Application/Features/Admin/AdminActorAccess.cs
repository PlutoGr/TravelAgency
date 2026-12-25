using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.Application.Features.Admin;

public sealed record AdminActor(
    User User,
    IReadOnlyList<string> Rights)
{
    public bool IsAdmin => User.Role == UserRole.Admin;
    public bool CanManageStaff => IsAdmin || Rights.Contains(ManagerRights.ManageStaff);
    public bool CanManageRights => IsAdmin || Rights.Contains(ManagerRights.ManageManagerRights);
    public bool SeesFullUserList => CanManageStaff;
}

public static class AdminActorAccess
{
    public static async Task<AdminActor> LoadAsync(
        ICurrentUserService currentUser,
        IUserRepository users,
        IManagerRightsStore rightsStore,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId == Guid.Empty)
            throw new UnauthorizedException("User is not authenticated.");

        var actor = await users.GetByIdAsync(currentUser.UserId, cancellationToken);
        if (actor is null || actor.IsBlocked)
            throw new ForbiddenException(UserAdminText.ActorNotAdmin);

        IReadOnlyList<string> rights = actor.Role == UserRole.Admin
            ? ManagerRights.All
            : actor.Role == UserRole.Manager
                ? rightsStore.ReadEnabledCodes(actor.Id)
                : [];

        var snapshot = new AdminActor(actor, rights);
        if (!snapshot.CanManageRights && !snapshot.CanManageStaff)
            throw new ForbiddenException(UserAdminText.ActorNotAdmin);

        return snapshot;
    }

    public static bool CanSeeCard(AdminActor actor, User target, IReadOnlyList<string> targetRights)
    {
        if (actor.SeesFullUserList)
            return true;

        return target.Role == UserRole.Manager;
    }

    public static bool CanSeeAudit(AdminActor actor, User target, IReadOnlyList<string> targetRights)
    {
        if (actor.IsAdmin)
            return true;

        if (actor.User.Id == target.Id)
            return false;

        if (target.Role == UserRole.Admin)
            return false;

        if (target.Role == UserRole.Manager && ManagerRightsDelegation.IsSenior(targetRights))
            return false;

        if (actor.CanManageStaff)
            return target.Role is UserRole.Client or UserRole.Manager;

        return actor.CanManageRights && target.Role == UserRole.Manager;
    }
}
