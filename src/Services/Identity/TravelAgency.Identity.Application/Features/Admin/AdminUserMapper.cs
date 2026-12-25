using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.Application.Features.Admin;

public static class AdminUserMapper
{
    public static AdminUserDto ToDto(User user, IReadOnlyList<string>? rights = null)
    {
        var codes = user.Role == UserRole.Manager
            ? ManagerRights.Normalize(rights)
            : [];
        var isManager = user.Role == UserRole.Manager;
        return new(
            user.Id,
            user.FirstName,
            user.LastName,
            user.Email,
            user.Phone,
            user.Role.ToRoleString(),
            user.IsBlocked ? UserAdminText.BlockedStatus : UserAdminText.ActiveStatus,
            user.CreatedAt,
            user.LastLoginAt,
            user.BlockedAt,
            user.BlockReason,
            codes,
            codes.Count,
            isManager && codes.Contains(ManagerRights.ManageManagerRights),
            isManager && codes.Count == 0);
    }

    public static UserAdminAuditItemDto ToAuditDto(UserAdminAudit audit, string actorName) =>
        new(
            audit.Id,
            audit.Action,
            audit.OldRole,
            audit.NewRole,
            audit.Reason,
            audit.ActorUserId,
            actorName,
            audit.CreatedAt,
            audit.ReadGrantedRights(),
            audit.ReadRevokedRights());
}
