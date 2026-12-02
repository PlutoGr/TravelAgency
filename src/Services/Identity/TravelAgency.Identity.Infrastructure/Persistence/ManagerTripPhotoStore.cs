using System.Data;
using Microsoft.EntityFrameworkCore;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Identity.Domain.Entities;

namespace TravelAgency.Identity.Infrastructure.Persistence;

public sealed class ManagerTripPhotoStore(IdentityDbContext db, TimeProvider clock) : IManagerTripPhotoStore
{
    public async Task<IReadOnlyList<ManagerTripPhoto>> ListAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await db.ManagerTripPhotos
            .AsNoTracking()
            .Where(photo => photo.UserId == userId)
            .OrderBy(photo => photo.CreatedAt)
            .ThenBy(photo => photo.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> TryAddAsync(
        Guid userId,
        Guid mediaFileId,
        int limit,
        CancellationToken cancellationToken = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var existing = await db.ManagerTripPhotos
            .Where(photo => photo.UserId == userId)
            .Select(photo => photo.CreatedAt)
            .ToListAsync(cancellationToken);
        if (existing.Count >= limit)
        {
            await tx.RollbackAsync(cancellationToken);
            return false;
        }

        var createdAt = clock.GetUtcNow().UtcDateTime;
        if (existing.Count > 0)
        {
            var latest = existing.Max();
            if (latest >= createdAt)
                createdAt = latest.AddTicks(1);
        }

        db.ManagerTripPhotos.Add(ManagerTripPhoto.Create(userId, mediaFileId, createdAt));
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<ManagerTripPhoto?> RemoveAsync(
        Guid userId,
        Guid photoId,
        CancellationToken cancellationToken = default)
    {
        var photo = await db.ManagerTripPhotos
            .SingleOrDefaultAsync(item => item.Id == photoId && item.UserId == userId, cancellationToken);
        if (photo is null)
            return null;

        db.ManagerTripPhotos.Remove(photo);
        await db.SaveChangesAsync(cancellationToken);
        return photo;
    }
}
