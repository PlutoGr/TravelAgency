using Microsoft.EntityFrameworkCore;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Identity.Infrastructure.Persistence;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.Infrastructure.Repositories;

public sealed class ManagerRightsStore(IdentityDbContext dbContext) : IManagerRightsStore
{
    public IReadOnlyList<string> ReadEnabledCodes(Guid userId)
    {
        var row = dbContext.ManagerRights.AsNoTracking().FirstOrDefault(item => item.UserId == userId);
        return row is null ? [] : ManagerRights.Normalize(row.ReadCodes());
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> ReadManyAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
            return new Dictionary<Guid, IReadOnlyList<string>>();

        var rows = await dbContext.ManagerRights.AsNoTracking()
            .Where(item => userIds.Contains(item.UserId))
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            item => item.UserId,
            item => ManagerRights.Normalize(item.ReadCodes()));
    }

    public async Task<ManagerRightsGrant?> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var local = dbContext.ManagerRights.Local.FirstOrDefault(item => item.UserId == userId);
        if (local is not null)
            return local;

        return await dbContext.ManagerRights.FirstOrDefaultAsync(item => item.UserId == userId, cancellationToken);
    }

    public void EnsureEmpty(Guid userId)
    {
        if (dbContext.ManagerRights.Local.Any(item => item.UserId == userId)
            || dbContext.ManagerRights.Any(item => item.UserId == userId))
            return;

        dbContext.ManagerRights.Add(ManagerRightsGrant.CreateEmpty(userId));
    }

    public void EnsureExisting(Guid userId, IReadOnlyList<string> codes)
    {
        if (dbContext.ManagerRights.Local.Any(item => item.UserId == userId)
            || dbContext.ManagerRights.Any(item => item.UserId == userId))
            return;

        dbContext.ManagerRights.Add(ManagerRightsGrant.CreateExisting(userId, codes));
    }

    public void Delete(Guid userId)
    {
        var row = dbContext.ManagerRights.Local.FirstOrDefault(item => item.UserId == userId)
            ?? dbContext.ManagerRights.FirstOrDefault(item => item.UserId == userId);
        if (row is not null)
            dbContext.ManagerRights.Remove(row);
    }
}
