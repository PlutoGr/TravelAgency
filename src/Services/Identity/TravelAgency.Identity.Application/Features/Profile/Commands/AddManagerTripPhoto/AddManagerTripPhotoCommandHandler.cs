using MediatR;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Identity.Application.Features.Profile.Commands.AddManagerTripPhoto;

public sealed class AddManagerTripPhotoCommandHandler(
    ICurrentUserService currentUserService,
    IUserRepository userRepository,
    IManagerTripPhotoStore photos,
    ITripPhotoMediaClient mediaClient) : IRequestHandler<AddManagerTripPhotoCommand, ManagerPublicCardDto>
{
    public async Task<ManagerPublicCardDto> Handle(AddManagerTripPhotoCommand command, CancellationToken cancellationToken)
    {
        if (!currentUserService.IsAuthenticated)
            throw new UnauthorizedException("User is not authenticated.");

        var user = await userRepository.GetByIdAsync(currentUserService.UserId, cancellationToken)
            ?? throw new NotFoundException("User not found.");
        if (user.Role is not (UserRole.Manager or UserRole.Admin))
            throw new ForbiddenException("Фото из поездок доступно менеджеру и администратору.");

        TripPhotoUploadResult uploaded;
        try
        {
            uploaded = await mediaClient.UploadAsync(
                command.Content,
                command.FileName,
                command.ContentType,
                command.SizeBytes,
                command.BearerToken,
                cancellationToken);
        }
        catch (BadRequestException)
        {
            throw;
        }
        catch (AppValidationException)
        {
            throw;
        }
        catch
        {
            throw new BadRequestException(TripPhotoText.UploadFailed);
        }

        bool added;
        try
        {
            added = await photos.TryAddAsync(
                user.Id,
                uploaded.MediaFileId,
                ManagerTripPhoto.MaxPerUser,
                cancellationToken);
        }
        catch
        {
            await TryDeleteAsync(uploaded.MediaFileId, command.BearerToken, cancellationToken);
            throw;
        }

        if (!added)
        {
            await TryDeleteAsync(uploaded.MediaFileId, command.BearerToken, cancellationToken);
            throw new BadRequestException(TripPhotoText.LimitReached);
        }

        var stored = await photos.ListAsync(user.Id, cancellationToken);
        return ProfileMapper.ToPublicCard(user, stored);
    }

    private async Task TryDeleteAsync(Guid mediaFileId, string? bearerToken, CancellationToken cancellationToken)
    {
        try
        {
            await mediaClient.DeleteAsync(mediaFileId, bearerToken, cancellationToken);
        }
        catch
        {
            // Привязки нет. Повторная уборка файла не должна прятать ответ про лимит.
        }
    }
}
