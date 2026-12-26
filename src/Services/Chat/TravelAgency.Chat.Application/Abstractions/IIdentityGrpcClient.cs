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
    string Role,
    bool IsBlocked = false)
{
    public static IdentityUserLookup Unavailable(Guid userId) =>
        new(IdentityLookupStatus.Unavailable, userId, string.Empty, string.Empty);

    public static IdentityUserLookup NotFound(Guid userId) =>
        new(IdentityLookupStatus.NotFound, userId, string.Empty, string.Empty);
}

public enum IdentityBatchStatus
{
    Ok,
    Unavailable
}

/// <summary>
/// Результат пакетного чтения. При сбое вызова пользователи пустые,
/// и каждый идентификатор читается как недоступный.
/// </summary>
public sealed record IdentityUsersLookup(IdentityBatchStatus Status, IReadOnlyList<IdentityUserLookup> Users)
{
    public static IdentityUsersLookup Unavailable() => new(IdentityBatchStatus.Unavailable, []);

    public static IdentityUsersLookup Ok(IReadOnlyList<IdentityUserLookup> users) =>
        new(IdentityBatchStatus.Ok, users);

    public IdentityUserLookup Find(Guid userId)
    {
        if (Status != IdentityBatchStatus.Ok)
            return IdentityUserLookup.Unavailable(userId);

        return Users.FirstOrDefault(user => user.UserId == userId) ?? IdentityUserLookup.NotFound(userId);
    }
}

/// <summary>Сводка пользователя из Identity. Сбой не бросает исключение.</summary>
public interface IIdentityGrpcClient
{
    Task<IdentityUserLookup> GetUserAsync(Guid userId, CancellationToken ct = default);

    Task<IdentityUsersLookup> GetUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);
}
