namespace TravelAgency.Identity.Application.Interfaces;

public interface IUserSessionLock
{
    /// <summary>
    /// Держит строку пользователя до конца операции: вход, refresh, пароль и заморозка не пересекаются.
    /// </summary>
    Task<T> ExecuteAsync<T>(Guid userId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    Task ExecuteAsync(Guid userId, Func<CancellationToken, Task> action, CancellationToken cancellationToken);
}
