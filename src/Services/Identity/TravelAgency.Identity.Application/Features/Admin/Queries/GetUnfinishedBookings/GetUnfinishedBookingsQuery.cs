using MediatR;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Identity.Application.Features.Admin.Queries.GetUnfinishedBookings;

public sealed record GetUnfinishedBookingsQuery(Guid UserId) : IRequest<UnfinishedBookingsCountDto>;

public sealed class GetUnfinishedBookingsQueryHandler(
    IUserRepository userRepository,
    IManagerRightsStore rightsStore,
    ICurrentUserService currentUser,
    IBookingQueueClient bookingQueue)
    : IRequestHandler<GetUnfinishedBookingsQuery, UnfinishedBookingsCountDto>
{
    public async Task<UnfinishedBookingsCountDto> Handle(
        GetUnfinishedBookingsQuery query,
        CancellationToken cancellationToken)
    {
        var actor = await AdminActorAccess.LoadAsync(currentUser, userRepository, rightsStore, cancellationToken);
        if (!actor.CanManageStaff)
            throw new ForbiddenException(UserAdminText.ActorNotAdmin);

        var user = await userRepository.GetByIdAsync(query.UserId, cancellationToken)
            ?? throw new NotFoundException(UserAdminText.UserNotFound);

        var targetRights = user.Role == UserRole.Manager
            ? rightsStore.ReadEnabledCodes(user.Id)
            : [];
        if (!AdminActorAccess.CanSeeCard(actor, user, targetRights))
            throw new NotFoundException(UserAdminText.UserNotFound);

        if (user.Role != UserRole.Manager)
            throw new BadRequestException(UserAdminText.UnfinishedOnlyForManager);

        var count = await bookingQueue.CountUnfinishedByManagerAsync(user.Id, cancellationToken);
        if (!count.Available)
            throw new ServiceUnavailableException(UserAdminText.BookingCountUnavailable);

        return new UnfinishedBookingsCountDto(count.Count);
    }
}
