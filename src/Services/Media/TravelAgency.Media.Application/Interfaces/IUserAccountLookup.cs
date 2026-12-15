namespace TravelAgency.Media.Application.Interfaces;

/// <summary>Учётная запись из Identity. Нужна только роль.</summary>
public sealed record UserAccount(Guid Id, string Role);

/// <summary>
/// Чтение роли пользователя. null — пользователя нет.
/// Недоступность сервиса — исключение UserDirectoryUnavailableException.
/// </summary>
public interface IUserAccountLookup
{
    Task<UserAccount?> FindAsync(Guid userId, CancellationToken ct);
}
