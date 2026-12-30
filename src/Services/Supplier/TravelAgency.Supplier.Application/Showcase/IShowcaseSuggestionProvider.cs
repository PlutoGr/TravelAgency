namespace TravelAgency.Supplier.Application.Showcase;

/// <summary>
/// Источник предложений направлений. В этом эпике реализации нет:
/// без поставщика список предложений читается только из сохранённых строк.
/// </summary>
public interface IShowcaseSuggestionProvider
{
    Task<IReadOnlyList<ShowcaseSuggestionDraft>> GetSuggestionsAsync(CancellationToken cancellationToken);
}

public sealed record ShowcaseSuggestionDraft(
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
    string Provider);
