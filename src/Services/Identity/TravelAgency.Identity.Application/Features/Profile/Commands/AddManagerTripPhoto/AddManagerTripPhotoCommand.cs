using MediatR;
using TravelAgency.Identity.Application.DTOs;

namespace TravelAgency.Identity.Application.Features.Profile.Commands.AddManagerTripPhoto;

public sealed record AddManagerTripPhotoCommand(
    Stream Content,
    string FileName,
    string ContentType,
    long SizeBytes,
    string? BearerToken) : IRequest<ManagerPublicCardDto>;
