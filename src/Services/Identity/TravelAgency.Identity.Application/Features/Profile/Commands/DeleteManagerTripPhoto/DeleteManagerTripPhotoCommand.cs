using MediatR;
using TravelAgency.Identity.Application.DTOs;

namespace TravelAgency.Identity.Application.Features.Profile.Commands.DeleteManagerTripPhoto;

public sealed record DeleteManagerTripPhotoCommand(Guid PhotoId, string? BearerToken) : IRequest<ManagerPublicCardDto>;
