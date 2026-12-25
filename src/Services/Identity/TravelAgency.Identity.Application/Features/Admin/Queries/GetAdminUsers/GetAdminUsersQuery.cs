using FluentValidation;
using MediatR;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.Application.Features.Admin.Queries.GetAdminUsers;

public sealed record GetAdminUsersQuery(string? Query, string? Role, string? Status, int Page, bool Senior)
    : IRequest<AdminUserListDto>;

public sealed class GetAdminUsersQueryValidator : AbstractValidator<GetAdminUsersQuery>
{
    public GetAdminUsersQueryValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThan(0)
            .WithMessage(UserAdminText.InvalidPage);

        RuleFor(x => x.Query)
            .MaximumLength(UserAdminText.MaxQueryLength)
            .WithMessage(UserAdminText.QueryTooLong);

        RuleFor(x => x.Role)
            .Must(role => string.IsNullOrWhiteSpace(role)
                || role is AppRoles.Client or AppRoles.Manager or AppRoles.Admin)
            .WithMessage(UserAdminText.UnknownRole);

        RuleFor(x => x.Status)
            .Must(status => string.IsNullOrWhiteSpace(status)
                || status.Equals(UserAdminText.ActiveStatus, StringComparison.OrdinalIgnoreCase)
                || status.Equals(UserAdminText.BlockedStatus, StringComparison.OrdinalIgnoreCase))
            .WithMessage(UserAdminText.UnknownStatus);
    }
}

public sealed class GetAdminUsersQueryHandler(
    IUserRepository userRepository,
    IManagerRightsStore rightsStore,
    ICurrentUserService currentUser,
    IBookingQueueClient bookingQueue)
    : IRequestHandler<GetAdminUsersQuery, AdminUserListDto>
{
    public async Task<AdminUserListDto> Handle(GetAdminUsersQuery query, CancellationToken cancellationToken)
    {
        var actor = await AdminActorAccess.LoadAsync(currentUser, userRepository, rightsStore, cancellationToken);

        UserRole? role = string.IsNullOrWhiteSpace(query.Role)
            ? null
            : UserRoleExtensions.FromString(query.Role);
        bool? blocked = string.IsNullOrWhiteSpace(query.Status)
            ? null
            : query.Status.Equals(UserAdminText.BlockedStatus, StringComparison.OrdinalIgnoreCase);

        var managersOnly = !actor.SeesFullUserList;
        if (managersOnly && role is not null && role != UserRole.Manager)
        {
            return new AdminUserListDto([], 0, query.Page, UserAdminText.PageSize);
        }

        var term = string.IsNullOrWhiteSpace(query.Query) ? null : query.Query.Trim();
        var (items, total) = await userRepository.SearchAsync(
            term,
            role,
            blocked,
            query.Page,
            UserAdminText.PageSize,
            cancellationToken,
            seniorOnly: query.Senior,
            managersOnly: managersOnly);

        var rights = await rightsStore.ReadManyAsync(items.Select(item => item.Id).ToList(), cancellationToken);
        var queueWithoutHandler = await QueueWithoutHandlerAsync(actor, cancellationToken);
        return new AdminUserListDto(
            items.Select(item => AdminUserMapper.ToDto(
                item,
                rights.TryGetValue(item.Id, out var codes) ? codes : [])).ToList(),
            total,
            query.Page,
            UserAdminText.PageSize,
            queueWithoutHandler);
    }

    private async Task<bool?> QueueWithoutHandlerAsync(AdminActor actor, CancellationToken cancellationToken)
    {
        if (!actor.IsAdmin)
            return null;

        var queue = await bookingQueue.CountUnfinishedQueueAsync(cancellationToken);
        if (!queue.Available)
            return null;

        if (queue.Count == 0)
            return false;

        var managerIds = await userRepository.ListActiveManagerIdsAsync(cancellationToken);
        var managerRights = await rightsStore.ReadManyAsync(managerIds, cancellationToken);
        var hasTakeQueue = managerRights.Values.Any(codes => codes.Contains(ManagerRights.TakeQueue));
        return !hasTakeQueue;
    }
}
