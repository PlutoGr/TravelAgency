namespace TravelAgency.Identity.Application.Abstractions;

public sealed record TripPhotoUploadResult(Guid MediaFileId);

/// <summary>
/// Загрузка и удаление фото поездки через Media. Ключи хранилища наружу не выходят.
/// </summary>
public interface ITripPhotoMediaClient
{
    Task<TripPhotoUploadResult> UploadAsync(
        Stream content,
        string fileName,
        string contentType,
        long sizeBytes,
        string? bearerToken,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid mediaFileId, string? bearerToken, CancellationToken cancellationToken = default);
}
