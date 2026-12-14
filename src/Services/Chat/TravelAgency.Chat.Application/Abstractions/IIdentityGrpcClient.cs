namespace TravelAgency.Chat.Application.Abstractions;

public enum IdentityLookupStatus
{
    Found,
    NotFound,
    Unavailable
}

public sealed record IdentityUserLookup(
    IdentityLookupStatus Status,
    Guid UserId,
    string DisplayName,
    string Role)
{
    public static IdentityUserLookup Unavailable(Guid userId) =>
        new(IdentityLookupStatus.Unavailable, userId, string.Empty, string.Empty);

    public static IdentityUserLookup NotFound(Guid userId) =>
        new(IdentityLookupStatus.NotFound, userId, string.Empty, string.Empty);
}

/// <summary>Сводка пользователя из Identity. Сбой не бросает исключение.</summary>
public interface IIdentityGrpcClient
{
    Task<IdentityUserLookup> GetUserAsync(Guid userId, CancellationToken ct = default);
}
