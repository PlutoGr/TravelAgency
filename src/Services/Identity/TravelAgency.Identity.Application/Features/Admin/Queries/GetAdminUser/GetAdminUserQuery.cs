using MediatR;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Identity.Application.Features.Admin.Queries.GetAdminUser;

public sealed record GetAdminUserQuery(Guid UserId) : IRequest<AdminUserDetailsDto>;

public sealed class GetAdminUserQueryHandler(
    IUserRepository userRepository,
    IUserAdminAuditRepository auditRepository,
    IManagerRightsStore rightsStore,
    ICurrentUserService currentUser)
    : IRequestHandler<GetAdminUserQuery, AdminUserDetailsDto>
{
    public async Task<AdminUserDetailsDto> Handle(GetAdminUserQuery query, CancellationToken cancellationToken)
    {
        var actor = await AdminActorAccess.LoadAsync(currentUser, userRepository, rightsStore, cancellationToken);
        var user = await userRepository.GetByIdAsync(query.UserId, cancellationToken)
            ?? throw new NotFoundException(UserAdminText.UserNotFound);

        var targetRights = user.Role == UserRole.Manager
            ? rightsStore.ReadEnabledCodes(user.Id)
            : [];

        if (!AdminActorAccess.CanSeeCard(actor, user, targetRights))
            throw new NotFoundException(UserAdminText.UserNotFound);

        IReadOnlyList<UserAdminAuditItemDto> items = [];
        if (AdminActorAccess.CanSeeAudit(actor, user, targetRights))
        {
            var audit = await auditRepository.ListForTargetAsync(user.Id, UserAdminText.AuditTake, cancellationToken);
            var names = await userRepository.GetDisplayNamesAsync(
                audit.Select(item => item.ActorUserId).Distinct().ToList(),
                cancellationToken);

            items = audit
                .Select(item => AdminUserMapper.ToAuditDto(
                    item,
                    names.TryGetValue(item.ActorUserId, out var name) ? name : "Неизвестный"))
                .ToList();
        }

        return new AdminUserDetailsDto(AdminUserMapper.ToDto(user, targetRights), items);
    }
}
