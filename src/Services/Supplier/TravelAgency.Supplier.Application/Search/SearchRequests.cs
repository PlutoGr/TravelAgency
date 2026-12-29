using MediatR;

namespace TravelAgency.Supplier.Application.Search;

public sealed record StartSearchCommand(SearchQueryRequest Query) : IRequest<SearchStartedDto>;

public sealed record GetSearchQuery(Guid SearchId, string? After) : IRequest<SearchPageDto>;

public sealed record GetStaffOfferQuery(Guid OfferId) : IRequest<OfferStaffDto>;

public sealed record ActualizeOfferCommand(Guid OfferId) : IRequest<ActualizeDto>;

public interface ISearchService
{
    Task<SearchStartedDto> StartAsync(SearchQueryRequest query, CancellationToken cancellationToken);
    Task<SearchPageDto> GetPageAsync(Guid searchId, string? after, CancellationToken cancellationToken);
    Task<OfferStaffDto> GetStaffOfferAsync(Guid offerId, CancellationToken cancellationToken);
    Task<ActualizeDto> ActualizeAsync(Guid offerId, Guid userId, CancellationToken cancellationToken);
}
