namespace TravelAgency.Chat.Domain.Interfaces;

public interface IChatPresenceRepository
{
    Task RecordVisitAsync(Guid userId, DateTime lastSeenAtUtc, bool isStaff, CancellationToken ct = default);

    /// <summary>Самое позднее время визита менеджера или админа. Пусто, если таких визитов нет.</summary>
    Task<DateTime?> LatestStaffVisitAsync(CancellationToken ct = default);

    Task<DateTime?> FindVisitAsync(Guid userId, CancellationToken ct = default);
}
