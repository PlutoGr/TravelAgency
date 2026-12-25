using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;

namespace TravelAgency.Identity.Domain.Interfaces;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(Guid id, CancellationToken ct = default);

    Task ReloadAsync(User user, CancellationToken ct = default);
    Task<User?> GetByEmailAsync(string email, CancellationToken ct = default);
    Task AddAsync(User user, CancellationToken ct = default);
    void Stage(User user);
    Task UpdateAsync(User user, CancellationToken ct = default);
    Task<bool> ExistsAsync(string email, CancellationToken ct = default);

    Task<(IReadOnlyList<User> Items, int Total)> SearchAsync(
        string? term,
        UserRole? role,
        bool? blocked,
        int page,
        int pageSize,
        CancellationToken ct = default,
        bool seniorOnly = false,
        bool managersOnly = false);

    Task<int> CountActiveAdminsAsync(CancellationToken ct = default);

    /// <summary>Активные менеджеры: роль Manager и нет блокировки.</summary>
    Task<IReadOnlyList<Guid>> ListActiveManagerIdsAsync(CancellationToken ct = default);

    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct = default);

    /// <summary>
    /// Пользователи с этими идентификаторами одним запросом.
    /// Неизвестные отсутствуют. Пустой вход даёт пустой список.
    /// </summary>
    Task<IReadOnlyList<User>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
}
