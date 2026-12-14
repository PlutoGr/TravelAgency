using Microsoft.EntityFrameworkCore;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Infrastructure.Persistence;

namespace TravelAgency.Chat.Infrastructure.Repositories;

public sealed class PresenceRepository(ChatDbContext db) : IChatPresenceRepository
{
    public async Task RecordVisitAsync(Guid userId, DateTime lastSeenAtUtc, bool isStaff, CancellationToken ct = default)
    {
        var utc = ChatPresence.Record(userId, lastSeenAtUtc, isStaff).LastSeenAt;

        var updated = await db.Presences
            .Where(item => item.UserId == userId && item.LastSeenAt <= utc)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(item => item.LastSeenAt, utc)
                    .SetProperty(item => item.IsStaff, isStaff),
                ct);
        if (updated > 0)
            return;

        if (await db.Presences.AnyAsync(item => item.UserId == userId, ct))
            return;

        db.Presences.Add(ChatPresence.Record(userId, utc, isStaff));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            await db.Presences
                .Where(item => item.UserId == userId && item.LastSeenAt <= utc)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(item => item.LastSeenAt, utc)
                        .SetProperty(item => item.IsStaff, isStaff),
                    ct);
        }
    }

    public Task<DateTime?> LatestStaffVisitAsync(CancellationToken ct = default) =>
        db.Presences
            .Where(item => item.IsStaff)
            .Select(item => (DateTime?)item.LastSeenAt)
            .MaxAsync(ct);

    public Task<DateTime?> FindVisitAsync(Guid userId, CancellationToken ct = default) =>
        db.Presences
            .Where(item => item.UserId == userId)
            .Select(item => (DateTime?)item.LastSeenAt)
            .SingleOrDefaultAsync(ct);
}
