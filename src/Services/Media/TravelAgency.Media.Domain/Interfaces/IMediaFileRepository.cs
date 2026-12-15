using TravelAgency.Media.Domain.Entities;

namespace TravelAgency.Media.Domain.Interfaces;

/// <summary>
/// Repository for media file metadata.
/// In-memory implementation: in-place mutations (e.g. MarkAsDeleted) are persisted via SaveChangesAsync.
/// Future EF Core implementation: tracked entities are persisted when SaveChangesAsync is called.
/// </summary>
public interface IMediaFileRepository
{
    Task<MediaFile?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<MediaFile>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>
    /// Sets <see cref="MediaFile.IsPublic"/> for active tour-image files. Missing ids,
    /// other purposes and deleted files are ignored. Already-public files stay public.
    /// </summary>
    Task MarkPublicAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    Task AddAsync(MediaFile file, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// Число файлов назначения, загруженных этим владельцем строго позже <paramref name="uploadedAfter"/>.
    /// </summary>
    Task<int> CountUploadsSinceAsync(
        string ownerId,
        string purpose,
        DateTimeOffset uploadedAfter,
        CancellationToken ct = default);

    /// <summary>Идентификаторы вложений, которым пора на проверку. Порядок — по времени загрузки.</summary>
    Task<IReadOnlyList<Guid>> ListDueScanIdsAsync(
        DateTimeOffset now,
        TimeSpan retryDelay,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Забирает файл в проверку один раз. Второй параллельный вызов получает false.
    /// </summary>
    Task<bool> TryClaimScanAsync(
        Guid id,
        DateTimeOffset now,
        TimeSpan retryDelay,
        CancellationToken ct = default);
}
