namespace TravelAgency.Media.Application.Interfaces;

/// <summary>
/// Спрашивает Chat, можно ли вызывающему видеть чат клиента.
/// Недоступность Chat — исключение ChatDirectoryUnavailableException.
/// </summary>
public interface IChatAccessLookup
{
    Task<bool> CanAccessAsync(
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        Guid chatClientId,
        CancellationToken ct);
}
