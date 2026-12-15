using Microsoft.EntityFrameworkCore;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Media.Infrastructure.Persistence;

namespace TravelAgency.Media.Infrastructure.Repositories;

/// <summary>
/// EF Core SQLite repository for media file metadata.
/// </summary>
public sealed class MediaFileRepository : IMediaFileRepository
{
    private readonly MediaDbContext _db;

    public MediaFileRepository(MediaDbContext db)
    {
        _db = db;
    }

    public async Task<MediaFile?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        await _db.MediaFiles
            .Include(f => f.Thumbnails)
            .FirstOrDefaultAsync(f => f.Id == id, ct);

    public async Task<IReadOnlyList<MediaFile>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
            return [];

        return await _db.MediaFiles
            .Include(f => f.Thumbnails)
            .Where(f => ids.Contains(f.Id))
            .ToListAsync(ct);
    }

    public async Task MarkPublicAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
            return;

        var files = await _db.MediaFiles
            .Where(f => ids.Contains(f.Id)
                && f.Status == MediaFileStatus.Active
                && f.Purpose == MediaPurposes.TourImage)
            .ToListAsync(ct);

        foreach (var file in files)
            file.MarkPublic();

        await _db.SaveChangesAsync(ct);
    }

    public Task AddAsync(MediaFile file, CancellationToken ct = default)
    {
        _db.MediaFiles.Add(file);
        return Task.CompletedTask;
    }

    public async Task SaveChangesAsync(CancellationToken ct = default) =>
        await _db.SaveChangesAsync(ct);

    public Task<int> CountUploadsSinceAsync(
        string ownerId,
        string purpose,
        DateTimeOffset uploadedAfter,
        CancellationToken ct = default) =>
        _db.MediaFiles.CountAsync(
            file => file.OwnerId == ownerId
                && file.Purpose == purpose
                && file.UploadedAt > uploadedAfter,
            ct);

    public async Task<IReadOnlyList<Guid>> ListDueScanIdsAsync(
        DateTimeOffset now,
        TimeSpan retryDelay,
        int limit,
        CancellationToken ct = default)
    {
        var threshold = now - retryDelay;
        return await _db.MediaFiles
            .Where(file => file.Purpose == MediaPurposes.ChatAttachment
                && file.ScanStatus == ScanStatuses.Pending
                && file.Status == MediaFileStatus.Active
                && (file.LastScanAttemptAt ?? DateTimeOffset.MinValue) <= threshold)
            .OrderBy(file => file.UploadedAt)
            .ThenBy(file => file.Id)
            .Take(limit)
            .Select(file => file.Id)
            .ToListAsync(ct);
    }

    public async Task<bool> TryClaimScanAsync(
        Guid id,
        DateTimeOffset now,
        TimeSpan retryDelay,
        CancellationToken ct = default)
    {
        var threshold = now - retryDelay;
        var claimed = await _db.MediaFiles
            .Where(file => file.Id == id
                && file.Purpose == MediaPurposes.ChatAttachment
                && file.ScanStatus == ScanStatuses.Pending
                && file.Status == MediaFileStatus.Active
                && (file.LastScanAttemptAt ?? DateTimeOffset.MinValue) <= threshold)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(file => file.ScanAttemptCount, file => file.ScanAttemptCount + 1)
                    .SetProperty(file => file.LastScanAttemptAt, now),
                ct);

        return claimed == 1;
    }
}
