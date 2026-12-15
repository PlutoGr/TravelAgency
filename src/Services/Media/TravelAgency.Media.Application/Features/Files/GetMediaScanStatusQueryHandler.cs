using MediatR;
using TravelAgency.Media.Application.Services;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Domain.Interfaces;

namespace TravelAgency.Media.Application.Features.Files;

public sealed record GetMediaScanStatusQuery(
    IReadOnlyList<Guid> Ids,
    Guid UserId,
    IReadOnlyList<string> Roles) : IRequest<MediaScanStatusResponse>;

public sealed record MediaScanStatusResponse(IReadOnlyList<MediaScanStatusItem> Files);

public sealed record MediaScanStatusItem(Guid Id, string? ScanStatus);

public sealed class GetMediaScanStatusQueryHandler(IMediaFileRepository repository)
    : IRequestHandler<GetMediaScanStatusQuery, MediaScanStatusResponse>
{
    public async Task<MediaScanStatusResponse> Handle(GetMediaScanStatusQuery request, CancellationToken ct)
    {
        if (request.Ids.Count == 0)
            return new MediaScanStatusResponse([]);

        var files = await repository.GetByIdsAsync(request.Ids, ct);
        var byId = files
            .Where(file => file.Status != MediaFileStatus.Deleted)
            .GroupBy(file => file.Id)
            .ToDictionary(group => group.Key, group => group.First());

        var visible = new List<MediaScanStatusItem>();
        var seen = new HashSet<Guid>();
        foreach (var id in request.Ids)
        {
            if (!seen.Add(id) || !byId.TryGetValue(id, out var file))
                continue;

            if (!MediaReadPolicy.CanRead(file, request.UserId, request.Roles))
                continue;

            visible.Add(new MediaScanStatusItem(file.Id, file.ScanStatus));
        }

        return new MediaScanStatusResponse(visible);
    }
}
