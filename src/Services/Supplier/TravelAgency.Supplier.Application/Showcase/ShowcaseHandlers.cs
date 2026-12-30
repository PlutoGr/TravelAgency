using MediatR;
using TravelAgency.Supplier.Application.Exceptions;

namespace TravelAgency.Supplier.Application.Showcase;

public sealed class ListDirectionsHandler(IShowcaseStore store) : IRequestHandler<ListDirectionsQuery, ShowcaseDirectionListDto>
{
    public Task<ShowcaseDirectionListDto> Handle(ListDirectionsQuery request, CancellationToken cancellationToken)
        => store.ListAsync(cancellationToken);
}

public sealed class CreateDirectionHandler(IShowcaseStore store) : IRequestHandler<CreateDirectionCommand, ShowcaseDirectionDto>
{
    public Task<ShowcaseDirectionDto> Handle(CreateDirectionCommand request, CancellationToken cancellationToken)
        => store.CreateAsync(request.Request, Domain.Showcase.ShowcaseDirectionRules.OriginManual, cancellationToken);
}

public sealed class UpdateDirectionHandler(IShowcaseStore store) : IRequestHandler<UpdateDirectionCommand, ShowcaseDirectionDto>
{
    public Task<ShowcaseDirectionDto> Handle(UpdateDirectionCommand request, CancellationToken cancellationToken)
    {
        if (request.Request.DepartureFrom is null || request.Request.DepartureTo is null || request.Request.Enabled is null)
            throw new AppValidationException("Нужны даты вылета «с», «по» и признак включения.");
        return store.UpdateAsync(request.Id, request.Request, cancellationToken);
    }
}

public sealed class DisableDirectionHandler(IShowcaseStore store) : IRequestHandler<DisableDirectionCommand, ShowcaseDirectionDto>
{
    public Task<ShowcaseDirectionDto> Handle(DisableDirectionCommand request, CancellationToken cancellationToken)
        => store.SetEnabledAsync(request.Id, false, cancellationToken);
}

public sealed class EnableDirectionHandler(IShowcaseStore store) : IRequestHandler<EnableDirectionCommand, ShowcaseDirectionDto>
{
    public Task<ShowcaseDirectionDto> Handle(EnableDirectionCommand request, CancellationToken cancellationToken)
        => store.SetEnabledAsync(request.Id, true, cancellationToken);
}

public sealed class ReorderDirectionsHandler(IShowcaseStore store) : IRequestHandler<ReorderDirectionsCommand, ShowcaseDirectionListDto>
{
    public Task<ShowcaseDirectionListDto> Handle(ReorderDirectionsCommand request, CancellationToken cancellationToken)
    {
        if (request.Request.Ids is null)
            throw new AppValidationException("Нужен полный список направлений.");
        return store.ReorderAsync(request.Request.Ids, cancellationToken);
    }
}

public sealed class ListSuggestionsHandler(IShowcaseStore store)
    : IRequestHandler<ListSuggestionsQuery, IReadOnlyList<ShowcaseSuggestionDto>>
{
    public Task<IReadOnlyList<ShowcaseSuggestionDto>> Handle(ListSuggestionsQuery request, CancellationToken cancellationToken)
        => store.ListSuggestionsAsync(request.State, cancellationToken);
}

public sealed class AcceptSuggestionHandler(IShowcaseStore store) : IRequestHandler<AcceptSuggestionCommand, ShowcaseSuggestionDto>
{
    public Task<ShowcaseSuggestionDto> Handle(AcceptSuggestionCommand request, CancellationToken cancellationToken)
        => store.AcceptSuggestionAsync(request.Id, cancellationToken);
}

public sealed class RejectSuggestionHandler(IShowcaseStore store) : IRequestHandler<RejectSuggestionCommand, ShowcaseSuggestionDto>
{
    public Task<ShowcaseSuggestionDto> Handle(RejectSuggestionCommand request, CancellationToken cancellationToken)
        => store.RejectSuggestionAsync(request.Id, cancellationToken);
}

public sealed class ListShowcaseLogHandler(IShowcaseStore store) : IRequestHandler<ListShowcaseLogQuery, ShowcaseLogPageDto>
{
    public Task<ShowcaseLogPageDto> Handle(ListShowcaseLogQuery request, CancellationToken cancellationToken)
    {
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 20 : Math.Min(request.PageSize, 100);
        return store.ListLogAsync(page, pageSize, cancellationToken);
    }
}
