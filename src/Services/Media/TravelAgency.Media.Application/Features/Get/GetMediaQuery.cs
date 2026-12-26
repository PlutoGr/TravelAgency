using MediatR;

namespace TravelAgency.Media.Application.Features.Get;

public sealed record GetMediaQuery(
    Guid Id,
    Guid UserId,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string>? Rights = null) : IRequest<GetMediaResponse>;

public sealed record GetMediaResponse(
    Stream Content,
    string ContentType,
    string FileName,
    bool IsPublic,
    bool IsPublicTourImage,
    string? ContentDisposition = null
);
