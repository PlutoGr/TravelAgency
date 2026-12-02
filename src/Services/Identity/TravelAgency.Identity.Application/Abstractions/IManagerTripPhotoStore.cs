using TravelAgency.Identity.Domain.Entities;

namespace TravelAgency.Identity.Application.Abstractions;

public interface IManagerTripPhotoStore
{
    Task<IReadOnlyList<ManagerTripPhoto>> ListAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Пишет снимок, если у пользователя меньше <paramref name="limit"/>.
    /// Проверка счётчика и вставка идут в одной транзакции. false — лимит уже достигнут.
    /// </summary>
    Task<bool> TryAddAsync(Guid userId, Guid mediaFileId, int limit, CancellationToken cancellationToken = default);

    /// <summary>Снимает свою привязку. Чужой или неизвестный id возвращает null.</summary>
    Task<ManagerTripPhoto?> RemoveAsync(Guid userId, Guid photoId, CancellationToken cancellationToken = default);
}
