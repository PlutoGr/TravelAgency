using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Media.Infrastructure.Persistence;
using TravelAgency.Media.Infrastructure.Scanning;

namespace TravelAgency.Media.Infrastructure.Repositories;

/// <summary>
/// EF Core SQLite repository for media file metadata.
/// </summary>
public sealed class MediaFileRepository : IMediaFileRepository
{
    private readonly MediaDbContext _db;
    private readonly IScanClaimObserver _claims;

    public MediaFileRepository(MediaDbContext db, IScanClaimObserver? claims = null)
    {
        _db = db;
        _claims = claims ?? new NoopScanClaimObserver();
    }

    public async Task<MediaFile?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        await _db.MediaFiles
            .Include(f => f.Thumbnails)
            .FirstOrDefaultAsync(f => f.Id == id, ct);

    public async Task<MediaFile?> FindActiveHotelImageByHashAsync(string contentHash, CancellationToken ct = default) =>
        await _db.MediaFiles
            .Include(f => f.Thumbnails)
            .FirstOrDefaultAsync(
                f => f.Purpose == MediaPurposes.HotelImage
                    && f.Status == MediaFileStatus.Active
                    && f.ContentHash == contentHash,
                ct);

    public async Task<MediaFile?> ReloadByIdAsync(Guid id, CancellationToken ct = default)
    {
        // EF.Property читает теневой ключ только в запросе к базе. В перечислении
        // ChangeTracker ключ берётся через EntityEntry, иначе проход падает, когда
        // в контексте уже есть миниатюры другой отслеживаемой строки.
        foreach (var entry in _db.ChangeTracker.Entries<MediaFileThumbnail>().ToList())
        {
            if (entry.Property<Guid>("MediaFileId").CurrentValue == id)
                entry.State = EntityState.Detached;
        }

        foreach (var entry in _db.ChangeTracker.Entries<MediaFile>().ToList())
        {
            if (entry.Entity.Id == id)
                entry.State = EntityState.Detached;
        }

        return await GetByIdAsync(id, ct);
    }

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

    public async Task<bool> TryRenewScanLeaseAsync(Guid id, DateTimeOffset leaseUntil, CancellationToken ct = default)
    {
        var updated = await _db.MediaFiles
            .Where(file => file.Id == id && file.ScanStatus == ScanStatuses.Pending)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(file => file.LastScanAttemptAt, leaseUntil),
                ct);

        return updated == 1;
    }

    public Task ReleaseScanAsync(Guid id, CancellationToken ct = default) =>
        _db.MediaFiles
            .Where(file => file.Id == id && file.ScanStatus == ScanStatuses.Pending)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(file => file.LastScanAttemptAt, (DateTimeOffset?)null),
                ct);

    public async Task<bool> TryClaimScanAsync(
        Guid id,
        DateTimeOffset now,
        TimeSpan retryDelay,
        DateTimeOffset leaseUntil,
        CancellationToken ct = default)
    {
        await _claims.BeforeClaimAsync();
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
                    .SetProperty(file => file.LastScanAttemptAt, leaseUntil),
                ct);

        _claims.OnClaimAttempted();
        return claimed == 1;
    }

    public Task DeferScanAsync(Guid id, DateTimeOffset attemptedAt, CancellationToken ct = default) =>
        _db.MediaFiles
            .Where(file => file.Id == id
                && file.ScanStatus == ScanStatuses.Pending
                && file.Status == MediaFileStatus.Active)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(file => file.LastScanAttemptAt, attemptedAt),
                ct);

    public async Task<bool> TryMarkScanCleanAsync(
        MediaFile file,
        string storageKey,
        IReadOnlyList<(string Key, int Width, int Height, string SizeCode)>? previews,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var updated = await _db.MediaFiles
            .Where(row => row.Id == file.Id
                && row.ScanStatus == ScanStatuses.Pending
                && row.Status == MediaFileStatus.Active)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.ScanStatus, ScanStatuses.Clean)
                    .SetProperty(row => row.StorageKey, storageKey)
                    .SetProperty(row => row.ContentType, file.ContentType)
                    .SetProperty(row => row.Width, file.Width)
                    .SetProperty(row => row.Height, file.Height),
                ct);

        if (updated != 1)
        {
            await tx.RollbackAsync(ct);
            _db.Entry(file).State = EntityState.Detached;
            return false;
        }

        await _db.Entry(file).ReloadAsync(ct);
        if (previews is not null)
        {
            foreach (var preview in previews)
                file.AddThumbnail(preview.Key, preview.Width, preview.Height, preview.SizeCode);
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> TryMarkScanBlockedAsync(Guid id, CancellationToken ct = default)
    {
        var updated = await _db.MediaFiles
            .Where(file => file.Id == id
                && file.ScanStatus == ScanStatuses.Pending
                && file.Status == MediaFileStatus.Active)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(file => file.ScanStatus, ScanStatuses.Blocked),
                ct);

        return updated == 1;
    }

    public async Task<bool> RevertCleanToPendingAsync(
        Guid id,
        string cleanKey,
        string quarantineKey,
        CancellationToken ct = default)
    {
        var updated = await _db.MediaFiles
            .Where(file => file.Id == id
                && file.ScanStatus == ScanStatuses.Clean
                && file.StorageKey == cleanKey)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(file => file.ScanStatus, ScanStatuses.Pending)
                    .SetProperty(file => file.StorageKey, quarantineKey),
                ct);

        return updated == 1;
    }

    public async Task<IReadOnlyList<(Guid Id, string StorageKey)>> ListBlockedQuarantineAsync(
        int limit,
        CancellationToken ct = default)
    {
        var rows = await _db.MediaFiles
            .Where(file => file.Purpose == MediaPurposes.ChatAttachment
                && file.ScanStatus == ScanStatuses.Blocked
                && file.StorageKey.StartsWith("quarantine/"))
            .OrderBy(file => file.UploadedAt)
            .Take(limit)
            .Select(file => new { file.Id, file.StorageKey })
            .ToListAsync(ct);

        return rows.Select(row => (row.Id, row.StorageKey)).ToArray();
    }

    public Task ForgetBlockedBytesAsync(Guid id, string purgedKey, CancellationToken ct = default) =>
        _db.MediaFiles
            .Where(file => file.Id == id
                && file.ScanStatus == ScanStatuses.Blocked
                && file.StorageKey.StartsWith("quarantine/"))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(file => file.StorageKey, purgedKey),
                ct);

    public async Task<bool> TryReserveChatUploadAsync(
        MediaFile file,
        int limit,
        DateTimeOffset uploadedAfter,
        CancellationToken ct = default)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            try
            {
                if (limit >= 0)
                {
                    var uploaded = await CountUploadsSinceAsync(file.OwnerId, file.Purpose, uploadedAfter, ct);
                    if (uploaded >= limit)
                    {
                        await tx.RollbackAsync(ct);
                        return false;
                    }
                }

                if (_db.Entry(file).State == EntityState.Detached)
                    await AddAsync(file, ct);

                await SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return true;
            }
            catch (Exception ex) when (IsSerializationConflict(ex))
            {
                // Конфликт на COMMIT уже завершает транзакцию на сервере.
                // Откат завершённой NpgsqlTransaction бросает InvalidOperationException и срывает повтор.
                await RollbackReservationAsync(tx);
                if (_db.Entry(file).State != EntityState.Detached)
                    _db.Entry(file).State = EntityState.Detached;
                FailReservationIfConflictPersists(attempt, ex);
            }
        }

        return false;
    }

    public async Task RemoveAsync(Guid id, CancellationToken ct = default)
    {
        var file = await _db.MediaFiles.FirstOrDefaultAsync(row => row.Id == id, ct);
        if (file is null)
            return;

        _db.MediaFiles.Remove(file);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<MediaFile>> ListExpiredChatAttachmentsAsync(
        DateTimeOffset uploadedAtOrBefore,
        int limit,
        CancellationToken ct = default)
    {
        if (limit <= 0)
            return [];

        return await _db.MediaFiles
            .Include(file => file.Thumbnails)
            .Where(file => file.Purpose == MediaPurposes.ChatAttachment
                && file.Status == MediaFileStatus.Active
                && !file.ChatAttached
                && file.UploadedAt <= uploadedAtOrBefore)
            .OrderBy(file => file.UploadedAt)
            .ThenBy(file => file.Id)
            .Take(limit)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> BindChatAttachmentsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct = default)
    {
        if (ids.Count == 0)
            return [];

        var wanted = ids.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (wanted.Length == 0)
            return [];

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var active = await _db.MediaFiles
            .Where(file => wanted.Contains(file.Id)
                && file.Purpose == MediaPurposes.ChatAttachment
                && file.Status == MediaFileStatus.Active)
            .Select(file => file.Id)
            .ToListAsync(ct);

        if (active.Count != wanted.Length)
        {
            await tx.RollbackAsync(ct);
            return [];
        }

        await _db.MediaFiles
            .Where(file => wanted.Contains(file.Id)
                && file.Purpose == MediaPurposes.ChatAttachment
                && file.Status == MediaFileStatus.Active)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(file => file.ChatAttached, true),
                ct);

        var bound = await _db.MediaFiles
            .Where(file => wanted.Contains(file.Id)
                && file.Purpose == MediaPurposes.ChatAttachment
                && file.Status == MediaFileStatus.Active
                && file.ChatAttached)
            .Select(file => file.Id)
            .ToListAsync(ct);

        if (bound.Count != wanted.Length)
        {
            await tx.RollbackAsync(ct);
            return [];
        }

        await tx.CommitAsync(ct);
        return bound;
    }

    public async Task<bool> TryMarkUnattachedChatDeletedAsync(
        Guid id,
        DateTimeOffset uploadedAtOrBefore,
        CancellationToken ct = default)
    {
        var file = await _db.MediaFiles.FirstOrDefaultAsync(row => row.Id == id, ct);
        if (file is null
            || file.Purpose != MediaPurposes.ChatAttachment
            || file.Status != MediaFileStatus.Active
            || file.ChatAttached
            || file.UploadedAt > uploadedAtOrBefore)
            return false;

        var updated = await _db.MediaFiles
            .Where(row => row.Id == id
                && row.Purpose == MediaPurposes.ChatAttachment
                && row.Status == MediaFileStatus.Active
                && !row.ChatAttached)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.Status, MediaFileStatus.Deleted),
                ct);

        return updated == 1;
    }

    public async Task<bool> TryMarkChatDraftDeletedAsync(Guid id, CancellationToken ct = default)
    {
        var updated = await _db.MediaFiles
            .Where(row => row.Id == id
                && row.Purpose == MediaPurposes.ChatAttachment
                && row.Status == MediaFileStatus.Active
                && !row.ChatAttached)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.Status, MediaFileStatus.Deleted),
                ct);

        return updated == 1;
    }

    public Task MarkDeletedChatAttachmentsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct = default)
    {
        if (ids.Count == 0)
            return Task.CompletedTask;

        var wanted = ids.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (wanted.Length == 0)
            return Task.CompletedTask;

        return _db.MediaFiles
            .Where(file => wanted.Contains(file.Id)
                && file.Purpose == MediaPurposes.ChatAttachment
                && file.Status == MediaFileStatus.Deleted
                && !file.ChatAttached)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(file => file.ChatAttached, true),
                ct);
    }

    public async Task<IReadOnlyList<MediaFile>> ListDeletedUnpurgedChatAttachmentsAsync(
        int limit,
        CancellationToken ct = default)
    {
        if (limit <= 0)
            return [];

        return await _db.MediaFiles
            .Include(file => file.Thumbnails)
            .Where(file => file.Purpose == MediaPurposes.ChatAttachment
                && file.Status == MediaFileStatus.Deleted
                && !file.ChatAttached
                && !file.StorageKey.StartsWith("purged/"))
            .OrderBy(file => file.UploadedAt)
            .ThenBy(file => file.Id)
            .Take(limit)
            .ToListAsync(ct);
    }

    public Task ForgetDeletedChatBytesAsync(Guid id, string purgedKey, CancellationToken ct = default) =>
        _db.MediaFiles
            .Where(file => file.Id == id
                && file.Purpose == MediaPurposes.ChatAttachment
                && file.Status == MediaFileStatus.Deleted
                && !file.StorageKey.StartsWith("purged/"))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(file => file.StorageKey, purgedKey),
                ct);

    internal static void FailReservationIfConflictPersists(int attempt, Exception exception)
    {
        if (!IsSerializationConflict(exception) || attempt < 3)
            return;

        throw new UploadReservationUnavailableException("Не удалось зарезервировать загрузку вложения.");
    }

    internal static async Task RollbackReservationAsync(IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception ex) when (IsCompletedTransaction(ex))
        {
            // Транзакция уже закрыта после неудачной фиксации: повтор начинается с новой.
        }
    }

    internal static bool IsCompletedTransaction(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is InvalidOperationException
                && current.Message.Contains("has completed", StringComparison.Ordinal)
                && current.Message.Contains("no longer usable", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static bool IsSerializationConflict(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres && postgres.SqlState == PostgresErrorCodes.SerializationFailure)
                return true;
        }

        return false;
    }
}
