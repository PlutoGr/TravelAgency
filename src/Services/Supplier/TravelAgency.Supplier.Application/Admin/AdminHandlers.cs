using MediatR;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Sources;

namespace TravelAgency.Supplier.Application.Admin;

public sealed class ListSourcesHandler(ISourceAdminStore store) : IRequestHandler<ListSourcesQuery, IReadOnlyList<SourceAdminDto>>
{
    public Task<IReadOnlyList<SourceAdminDto>> Handle(ListSourcesQuery request, CancellationToken cancellationToken)
        => store.ListSourcesAsync(cancellationToken);
}

public sealed class UpdateSourceHandler(ISourceAdminStore store, ISourceHost host)
    : IRequestHandler<UpdateSourceCommand, SourceAdminDto>
{
    public async Task<SourceAdminDto> Handle(UpdateSourceCommand request, CancellationToken cancellationToken)
    {
        var updated = await store.UpdateSourceAsync(request.Id, request.Request, cancellationToken);
        await host.ReloadAsync(cancellationToken);
        return updated;
    }
}

public sealed class StartSourceRunHandler(ISourceHost host) : IRequestHandler<StartSourceRunCommand, StartRunResponse>
{
    public async Task<StartRunResponse> Handle(StartSourceRunCommand request, CancellationToken cancellationToken)
    {
        if (!JobKinds.IsKnown(request.JobKind))
            throw new AppValidationException("Неизвестный вид задачи.");

        var runId = await host.StartRunAsync(request.SourceId, request.JobKind, cancellationToken);
        return new StartRunResponse(runId);
    }
}

public sealed class ListRunsHandler(ISourceAdminStore store) : IRequestHandler<ListRunsQuery, SourceRunListDto>
{
    public Task<SourceRunListDto> Handle(ListRunsQuery request, CancellationToken cancellationToken)
    {
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize is < 1 or > 100 ? 20 : request.PageSize;
        return store.ListRunsAsync(request.SourceId, request.Status, page, pageSize, cancellationToken);
    }
}

public sealed class GetAdminMetricsHandler(ISourceAdminStore store) : IRequestHandler<GetAdminMetricsQuery, AdminMetricsDto>
{
    public Task<AdminMetricsDto> Handle(GetAdminMetricsQuery request, CancellationToken cancellationToken)
        => store.GetMetricsAsync(cancellationToken);
}
