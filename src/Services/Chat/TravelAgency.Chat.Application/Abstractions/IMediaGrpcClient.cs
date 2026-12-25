namespace TravelAgency.Chat.Application.Abstractions;

public sealed record MediaFileRecord(
    Guid Id,
    string OwnerId,
    string ContentType,
    string Purpose,
    string ScanStatus,
    Guid? ChatClientId,
    string FileName,
    long SizeBytes,
    bool ChatAsFile = false);

public interface IMediaGrpcClient
{
    /// <summary>
    /// Метаданные файлов. Неизвестные идентификаторы пропускаются.
    /// Недоступность Media — ServiceUnavailableException.
    /// </summary>
    Task<IReadOnlyList<MediaFileRecord>> GetFilesAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct);

    /// <summary>
    /// Помечает вложения отправленными. Возвращает идентификаторы, которые Media принял.
    /// Недоступность Media — ServiceUnavailableException.
    /// </summary>
    Task<IReadOnlyList<Guid>> BindChatAttachmentsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct);
}
