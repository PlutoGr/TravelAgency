using TravelAgency.Identity.Domain.Entities;

namespace TravelAgency.Identity.Domain.Interfaces;

public interface IManagerRightsStore
{
    IReadOnlyList<string> ReadEnabledCodes(Guid userId);

    Task<ManagerRightsGrant?> GetAsync(Guid userId, CancellationToken cancellationToken = default);

    void EnsureEmpty(Guid userId);

    void EnsureExisting(Guid userId, IReadOnlyList<string> codes);

    void Delete(Guid userId);
}
