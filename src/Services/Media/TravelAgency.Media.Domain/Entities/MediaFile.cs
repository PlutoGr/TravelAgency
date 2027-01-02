using TravelAgency.Media.Domain.Enums;

namespace TravelAgency.Media.Domain.Entities;

public sealed class MediaFile
{
    private readonly List<MediaFileThumbnail> _thumbnails = [];

    public Guid Id { get; private set; }
    public string OriginalFileName { get; private set; } = default!;
    public string ContentType { get; private set; } = default!;
    public long SizeBytes { get; private set; }
    public string StorageKey { get; private set; } = default!;
    public string OwnerId { get; private set; } = default!;
    public MediaFileStatus Status { get; private set; }
    public DateTimeOffset UploadedAt { get; private set; }

    /// <summary>
    /// False until a service calls MarkMediaFilesPublic. There is no reverse transition:
    /// a cover that was once published must stay readable for favorites of an unpublished tour.
    /// </summary>
    public bool IsPublic { get; private set; }

    /// <summary>Pixel width of the original. Null for files uploaded before tour images.</summary>
    public int? Width { get; private set; }

    /// <summary>Pixel height of the original. Null for files uploaded before tour images.</summary>
    public int? Height { get; private set; }

    /// <summary><see cref="MediaPurposes"/>. Defaults to general so existing rows are not tour images.</summary>
    public string Purpose { get; private set; } = MediaPurposes.General;

    /// <summary>
    /// Статус проверки вложения чата (<see cref="ScanStatuses"/>).
    /// Пусто у файлов других назначений.
    /// </summary>
    public string? ScanStatus { get; private set; }

    /// <summary>Клиент чата, к которому относится вложение. Пусто у других назначений.</summary>
    public Guid? ChatClientId { get; private set; }

    /// <summary>Время последней попытки проверки. Пусто, пока попытки не было.</summary>
    public DateTimeOffset? LastScanAttemptAt { get; private set; }

    /// <summary>Сколько раз файл брали на проверку.</summary>
    public int ScanAttemptCount { get; private set; }

    /// <summary>
    /// Вложение чата отправлено «как файл»: картинка показывается строкой, без сжатия на клиенте.
    /// У прочих файлов всегда false.
    /// </summary>
    public bool ChatAsFile { get; private set; }

    /// <summary>
    /// Вложение чата уже попало в сообщение. Уборка неотправленного файла такую строку не трогает.
    /// У прочих файлов всегда false.
    /// </summary>
    public bool ChatAttached { get; private set; }

    /// <summary>Источник фото отеля. Пусто у других назначений.</summary>
    public string? Source { get; private set; }

    /// <summary>Лицензия фото отеля. Пусто у других назначений.</summary>
    public string? License { get; private set; }

    /// <summary>Указание авторства. Пусто, если лицензия его не требует.</summary>
    public string? Attribution { get; private set; }

    /// <summary>SHA-256 содержимого hotel-image в hex. Пусто у других назначений.</summary>
    public string? ContentHash { get; private set; }

    public IReadOnlyList<MediaFileThumbnail> Thumbnails => _thumbnails.AsReadOnly();

    private MediaFile() { }

    public static MediaFile Create(
        string originalFileName,
        string contentType,
        long sizeBytes,
        string storageKey,
        string ownerId,
        string purpose = MediaPurposes.General,
        int? width = null,
        int? height = null,
        Guid? id = null,
        DateTimeOffset? uploadedAt = null,
        Guid? chatClientId = null,
        string? scanStatus = null,
        bool chatAsFile = false)
    {
        return new MediaFile
        {
            Id = id is null || id == Guid.Empty ? Guid.NewGuid() : id.Value,
            OriginalFileName = originalFileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            StorageKey = storageKey,
            OwnerId = ownerId,
            Status = MediaFileStatus.Active,
            UploadedAt = uploadedAt ?? DateTimeOffset.UtcNow,
            IsPublic = false,
            Purpose = string.IsNullOrWhiteSpace(purpose) ? MediaPurposes.General : purpose,
            Width = width,
            Height = height,
            ChatClientId = chatClientId,
            ScanStatus = string.IsNullOrWhiteSpace(scanStatus) ? null : scanStatus,
            ChatAsFile = chatAsFile
        };
    }

    /// <summary>Записывает сведения о лицензии hotel-image. Повторная запись тех же байтов их не меняет.</summary>
    public void SetHotelImageLicense(string source, string license, string? attribution, string contentHash)
    {
        Source = source;
        License = license;
        Attribution = string.IsNullOrWhiteSpace(attribution) ? null : attribution;
        ContentHash = contentHash;
    }

    public void AddThumbnail(string storageKey, int width, int height, string? sizeCode = null)
    {
        _thumbnails.Add(new MediaFileThumbnail(storageKey, width, height, sizeCode));
    }

    /// <summary>
    /// One-way publication. Repeated calls stay public. Nothing in the model sets the flag back to false.
    /// </summary>
    public void MarkPublic()
    {
        IsPublic = true;
    }

    /// <summary>
    /// Меняет назначение у той же строки. Id и ключ хранилища не меняются.
    /// </summary>
    public void ChangePurpose(string purpose)
    {
        if (string.IsNullOrWhiteSpace(purpose))
            throw new ArgumentException("Purpose is required.", nameof(purpose));

        Purpose = purpose;
    }

    public void MarkAsDeleted()
    {
        Status = MediaFileStatus.Deleted;
    }

    /// <summary>Помечает вложение чата отправленным. Повтор безопасен. Другое назначение не меняется.</summary>
    public void MarkChatAttached()
    {
        if (!MediaPurposes.IsChatAttachment(Purpose))
            return;

        ChatAttached = true;
    }

    /// <summary>Файл чистый: ключ указывает на обычное хранилище, не на карантин.</summary>
    public void MarkScanClean(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
            throw new ArgumentException("Storage key is required.", nameof(storageKey));

        StorageKey = storageKey;
        ScanStatus = ScanStatuses.Clean;
    }

    /// <summary>Вредоносное содержимое удалено. Строка метаданных остаётся.</summary>
    public void MarkScanBlocked()
    {
        ScanStatus = ScanStatuses.Blocked;
    }

    /// <summary>Пока байты ещё пишутся в карантин, проверку не начинать.</summary>
    public void HoldScan(DateTimeOffset until) => LastScanAttemptAt = until;

    /// <summary>Содержимое не оказалось картинкой, которую можно отдать как изображение.</summary>
    public void NoteNotAnImage()
    {
        var declaredImage = ContentType is "image/jpeg" or "image/png" or "image/webp" or "image/gif";
        if (!declaredImage && Width is null && Height is null)
            return;

        ContentType = "application/octet-stream";
        Width = null;
        Height = null;
    }
}
