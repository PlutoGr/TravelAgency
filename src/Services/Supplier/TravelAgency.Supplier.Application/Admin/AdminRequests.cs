using MediatR;

namespace TravelAgency.Supplier.Application.Admin;

public sealed record ListSourcesQuery : IRequest<IReadOnlyList<SourceAdminDto>>;

public sealed record UpdateSourceCommand(Guid Id, UpdateSourceRequest Request) : IRequest<SourceAdminDto>;

public sealed record StartSourceRunCommand(Guid SourceId, string JobKind) : IRequest<StartRunResponse>;

public sealed record ListRunsQuery(Guid? SourceId, string? Status, int Page, int PageSize) : IRequest<SourceRunListDto>;

public sealed record GetAdminMetricsQuery : IRequest<AdminMetricsDto>;
