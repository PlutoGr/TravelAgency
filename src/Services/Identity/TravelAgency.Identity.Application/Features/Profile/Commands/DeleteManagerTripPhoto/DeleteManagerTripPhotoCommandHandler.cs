using MediatR;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Identity.Application.Features.Profile.Commands.DeleteManagerTripPhoto;

public sealed class DeleteManagerTripPhotoCommandHandler(
    ICurrentUserService currentUserService,
    IUserRepository userRepository,
    IManagerTripPhotoStore photos,
    ITripPhotoMediaClient mediaClient) : IRequestHandler<DeleteManagerTripPhotoCommand, ManagerPublicCardDto>
{
    public async Task<ManagerPublicCardDto> Handle(DeleteManagerTripPhotoCommand command, CancellationToken cancellationToken)
    {
        if (!currentUserService.IsAuthenticated)
            throw new UnauthorizedException("User is not authenticated.");

        var user = await userRepository.GetByIdAsync(currentUserService.UserId, cancellationToken)
            ?? throw new NotFoundException("User not found.");
        if (user.Role is not (UserRole.Manager or UserRole.Admin))
            throw new ForbiddenException("Фото из поездок доступно менеджеру и администратору.");

        var removed = await photos.RemoveAsync(user.Id, command.PhotoId, cancellationToken);
        if (removed is null)
            throw new NotFoundException(TripPhotoText.NotFound);

        try
        {
            await mediaClient.DeleteAsync(removed.MediaFileId, command.BearerToken, cancellationToken);
        }
        catch
        {
            // Привязка уже снята. Сбой Media не возвращает снимок в карточку.
        }

        var stored = await photos.ListAsync(user.Id, cancellationToken);
        return ProfileMapper.ToPublicCard(user, stored);
    }
}
