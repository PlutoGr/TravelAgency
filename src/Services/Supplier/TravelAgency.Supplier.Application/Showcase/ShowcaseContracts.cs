using MediatR;

namespace TravelAgency.Supplier.Application.Showcase;

public sealed record CreateDirectionRequest(
    Guid? SourceId,
    Guid CountryId,
    Guid DepartureCityId,
    Guid? ResortId,
    DateOnly? DepartureFrom,
    DateOnly? DepartureTo,
    DateOnly? ValidUntil,
    string? Note,
    bool? Enabled);

public sealed record UpdateDirectionRequest(
    Guid? ResortId,
    DateOnly? DepartureFrom,
    DateOnly? DepartureTo,
    DateOnly? ValidUntil,
    string? Note,
    bool? Enabled);

public sealed record ReorderDirectionsRequest(IReadOnlyList<Guid>? Ids);

public sealed record ShowcaseDirectionDto(
    Guid Id,
    Guid? SourceId,
    Guid CountryId,
    Guid DepartureCityId,
    Guid? ResortId,
    DateOnly DepartureFrom,
    DateOnly DepartureTo,
    bool Enabled,
    DateOnly? ValidUntil,
    int Position,
    string Origin,
    string? Note,
    string State,
    string StateLabel,
    DateTimeOffset? LastUpdatedAt,
    int HotelsWithPrice,
    int RequestsUsedToday,
    decimal BackgroundShare,
    bool Waiting);

public sealed record ShowcaseBudgetDto(
    Guid SourceId,
    int DailyLimit,
    int BackgroundLimit,
    int BackgroundUsed,
    int BackgroundRemaining);

public sealed record ShowcaseDirectionListDto(
    IReadOnlyList<ShowcaseDirectionDto> Items,
    IReadOnlyList<ShowcaseBudgetDto> Budgets);

public sealed record ShowcaseSuggestionDto(
    Guid Id,
    string Kind,
    Guid? DirectionId,
    Guid? SourceId,
    Guid CountryId,
    Guid DepartureCityId,
    Guid? ResortId,
    DateOnly? DepartureFrom,
    DateOnly? DepartureTo,
    string Reason,
    int EstimatedRequestsPerDay,
    string State,
    string Provider,
    DateTimeOffset CreatedAt);

public sealed record ShowcaseLogItemDto(
    Guid Id,
    Guid? DirectionId,
    DateTimeOffset At,
    Guid? ActorId,
    string ActorRole,
    string Action,
    string Details);

public sealed record ShowcaseLogPageDto(
    IReadOnlyList<ShowcaseLogItemDto> Items,
    int Total,
    int Page,
    int PageSize);

public sealed record ListDirectionsQuery : IRequest<ShowcaseDirectionListDto>;
public sealed record CreateDirectionCommand(CreateDirectionRequest Request) : IRequest<ShowcaseDirectionDto>;
public sealed record UpdateDirectionCommand(Guid Id, UpdateDirectionRequest Request) : IRequest<ShowcaseDirectionDto>;
public sealed record DisableDirectionCommand(Guid Id) : IRequest<ShowcaseDirectionDto>;
public sealed record EnableDirectionCommand(Guid Id) : IRequest<ShowcaseDirectionDto>;
public sealed record ReorderDirectionsCommand(ReorderDirectionsRequest Request) : IRequest<ShowcaseDirectionListDto>;
public sealed record ListSuggestionsQuery(string? State) : IRequest<IReadOnlyList<ShowcaseSuggestionDto>>;
public sealed record AcceptSuggestionCommand(Guid Id) : IRequest<ShowcaseSuggestionDto>;
public sealed record RejectSuggestionCommand(Guid Id) : IRequest<ShowcaseSuggestionDto>;
public sealed record ListShowcaseLogQuery(int Page, int PageSize) : IRequest<ShowcaseLogPageDto>;

public interface IShowcaseStore
{
    Task<ShowcaseDirectionListDto> ListAsync(CancellationToken cancellationToken);
    Task<ShowcaseDirectionDto> CreateAsync(CreateDirectionRequest request, string origin, CancellationToken cancellationToken);
    Task<ShowcaseDirectionDto> UpdateAsync(Guid id, UpdateDirectionRequest request, CancellationToken cancellationToken);
    Task<ShowcaseDirectionDto> SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken);
    Task<ShowcaseDirectionListDto> ReorderAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken);
    Task<IReadOnlyList<ShowcaseSuggestionDto>> ListSuggestionsAsync(string? state, CancellationToken cancellationToken);
    Task<ShowcaseSuggestionDto> AcceptSuggestionAsync(Guid id, CancellationToken cancellationToken);
    Task<ShowcaseSuggestionDto> RejectSuggestionAsync(Guid id, CancellationToken cancellationToken);
    Task<ShowcaseLogPageDto> ListLogAsync(int page, int pageSize, CancellationToken cancellationToken);
}
