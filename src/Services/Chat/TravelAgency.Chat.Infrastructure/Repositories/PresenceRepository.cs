using Microsoft.EntityFrameworkCore;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Infrastructure.Persistence;

namespace TravelAgency.Chat.Infrastructure.Repositories;

public sealed class PresenceRepository(ChatDbContext db) : IChatPresenceRepository
{
    public async Task RecordVisitAsync(Guid userId, DateTime lastSeenAtUtc, bool isStaff, CancellationToken ct = default)
    {
        var row = await db.Presences.SingleOrDefaultAsync(item => item.UserId == userId, ct);
        if (row is null)
            db.Presences.Add(ChatPresence.Record(userId, lastSeenAtUtc, isStaff));
        else
            row.Update(lastSeenAtUtc, isStaff);

        await db.SaveChangesAsync(ct);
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
