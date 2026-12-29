using MediatR;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Supplier.Application.Search;

public sealed class StartSearchHandler(ISearchService search) : IRequestHandler<StartSearchCommand, SearchStartedDto>
{
    public Task<SearchStartedDto> Handle(StartSearchCommand request, CancellationToken cancellationToken)
        => search.StartAsync(request.Query, cancellationToken);
}

public sealed class GetSearchHandler(ISearchService search) : IRequestHandler<GetSearchQuery, SearchPageDto>
{
    public Task<SearchPageDto> Handle(GetSearchQuery request, CancellationToken cancellationToken)
        => search.GetPageAsync(request.SearchId, request.After, cancellationToken);
}

public sealed class GetStaffOfferHandler(ISearchService search) : IRequestHandler<GetStaffOfferQuery, OfferStaffDto>
{
    public Task<OfferStaffDto> Handle(GetStaffOfferQuery request, CancellationToken cancellationToken)
        => search.GetStaffOfferAsync(request.OfferId, cancellationToken);
}

public sealed class ActualizeOfferHandler(ISearchService search, ICurrentUserService currentUser)
    : IRequestHandler<ActualizeOfferCommand, ActualizeDto>
{
    public Task<ActualizeDto> Handle(ActualizeOfferCommand request, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated)
            throw new AppExceptionUnauthorized();
        return search.ActualizeAsync(request.OfferId, currentUser.UserId, cancellationToken);
    }
}

public sealed class AppExceptionUnauthorized() : AppException("Требуется вход.", 401);
