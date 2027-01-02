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

    /// <summary>Активный hotel-image с тем же хешем содержимого. Иначе null.</summary>
    Task<MediaFile?> FindActiveHotelImageByHashAsync(string contentHash, CancellationToken ct = default);

    /// <summary>Читает строку из базы заново, без уже отслеживаемой сущности.</summary>
    Task<MediaFile?> ReloadByIdAsync(Guid id, CancellationToken ct = default);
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

    /// <summary>Продлевает захват, пока файл ещё «Проверяется».</summary>
    Task<bool> TryRenewScanLeaseAsync(Guid id, DateTimeOffset leaseUntil, CancellationToken ct = default);

    /// <summary>После записи байтов файл можно брать на проверку сразу.</summary>
    Task ReleaseScanAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Забирает файл в проверку один раз. Второй параллельный вызов получает false.
    /// <paramref name="leaseUntil"/> держит файл до конца проверки, даже если она длиннее паузы повтора.
    /// </summary>
    Task<bool> TryClaimScanAsync(
        Guid id,
        DateTimeOffset now,
        TimeSpan retryDelay,
        DateTimeOffset leaseUntil,
        CancellationToken ct = default);

    /// <summary>
    /// После неудачной проверки возвращает паузу: следующий проход не раньше retryDelay от <paramref name="attemptedAt"/>.
    /// </summary>
    Task DeferScanAsync(Guid id, DateTimeOffset attemptedAt, CancellationToken ct = default);

    /// <summary>
    /// Ставит «Проверен» и, если есть, строки миниатюр одним сохранением.
    /// Только у активной строки, которая ещё «Проверяется». Иначе false и строка не меняется.
    /// </summary>
    Task<bool> TryMarkScanCleanAsync(
        MediaFile file,
        string storageKey,
        IReadOnlyList<(string Key, int Width, int Height, string SizeCode)>? previews,
        CancellationToken ct = default);

    /// <summary>
    /// Ставит «Заблокирован», только пока статус ещё «Проверяется».
    /// </summary>
    Task<bool> TryMarkScanBlockedAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Возвращает «Проверяется», если этот проход сам поставил «Проверен» и миниатюра не сохранилась.
    /// </summary>
    Task<bool> RevertCleanToPendingAsync(
        Guid id,
        string cleanKey,
        string quarantineKey,
        CancellationToken ct = default);

    /// <summary>Заблокированные файлы, чьи байты ещё лежат в карантине.</summary>
    Task<IReadOnlyList<(Guid Id, string StorageKey)>> ListBlockedQuarantineAsync(
        int limit,
        CancellationToken ct = default);

    /// <summary>Забывает ключ карантина после удаления байтов заблокированного файла.</summary>
    Task ForgetBlockedBytesAsync(Guid id, string purgedKey, CancellationToken ct = default);

    /// <summary>
    /// Считает загрузки и добавляет строку в одной сериализуемой транзакции.
    /// false — лимит уже выбран или параллельная вставка его пересекла.
    /// </summary>
    Task<bool> TryReserveChatUploadAsync(
        MediaFile file,
        int limit,
        DateTimeOffset uploadedAfter,
        CancellationToken ct = default);

    /// <summary>Удаляет строку, если байты так и не сохранились.</summary>
    Task RemoveAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Активные вложения чата, загруженные не позже <paramref name="uploadedAtOrBefore"/>.
    /// Порядок — по времени загрузки.
    /// </summary>
    Task<IReadOnlyList<MediaFile>> ListExpiredChatAttachmentsAsync(
        DateTimeOffset uploadedAtOrBefore,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Ставит <see cref="MediaFile.ChatAttached"/> активным вложениям чата.
    /// Возвращает идентификаторы, которые после вызова привязаны.
    /// </summary>
    Task<IReadOnlyList<Guid>> BindChatAttachmentsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct = default);

    /// <summary>
    /// Помечает файл удалённым, только пока он активное непривязанное вложение чата
    /// и загружен не позже <paramref name="uploadedAtOrBefore"/>.
    /// </summary>
    Task<bool> TryMarkUnattachedChatDeletedAsync(
        Guid id,
        DateTimeOffset uploadedAtOrBefore,
        CancellationToken ct = default);

    /// <summary>
    /// Помечает удалённым активное непривязанное вложение чата.
    /// Ложь, если файл уже привязан, удалён или не является вложением чата.
    /// </summary>
    Task<bool> TryMarkChatDraftDeletedAsync(Guid id, CancellationToken ct = default);

    /// <summary>Помечает удалённые вложения чата привязанными, чтобы уборка их больше не выбирала.</summary>
    Task MarkDeletedChatAttachmentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>Удалённые непривязанные вложения чата, чьи байты ещё не стёрты из хранилища.</summary>
    Task<IReadOnlyList<MediaFile>> ListDeletedUnpurgedChatAttachmentsAsync(
        int limit,
        CancellationToken ct = default);

    /// <summary>Забывает ключ хранилища после повторного удаления байтов.</summary>
    Task ForgetDeletedChatBytesAsync(Guid id, string purgedKey, CancellationToken ct = default);
}
