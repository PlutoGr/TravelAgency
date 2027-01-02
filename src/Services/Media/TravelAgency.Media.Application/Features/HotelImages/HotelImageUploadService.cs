using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Services;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Interfaces;

namespace TravelAgency.Media.Application.Features.HotelImages;

public sealed class HotelImageUploadService(
    IStorageService storage,
    IImageProcessingService images,
    IMediaFileRepository repository,
    ILogger<HotelImageUploadService> logger)
{
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/png", "image/webp", "image/gif"
    };

    public async Task<Guid> UploadAsync(
        string fileName,
        string contentType,
        string source,
        string license,
        string? attribution,
        Stream content,
        CancellationToken ct)
    {
        ValidateMetadata(source, license, attribution);

        if (string.IsNullOrWhiteSpace(fileName))
            throw Invalid("Имя файла обязательно.");
        if (string.IsNullOrWhiteSpace(contentType) || !AllowedTypes.Contains(contentType))
            throw Invalid("Допустимы JPEG, PNG, WebP или GIF.");

        var tempPath = Path.Combine(Path.GetTempPath(), "hotel-image-" + Guid.NewGuid().ToString("N"));
        try
        {
            var size = await CopyBoundedAsync(content, tempPath, ct);
            if (size == 0)
                throw Invalid("Файл пустой.");

            await using var file = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!await FileContentValidator.ValidateAsync(file, contentType, ct))
                throw Invalid("Содержимое файла не совпадает с заявленным типом.");

            ImageDimensions dimensions;
            try
            {
                dimensions = await images.GetDimensionsAsync(file, ct);
            }
            catch (Exception)
            {
                throw Invalid("Файл не является допустимым изображением.");
            }

            file.Position = 0;
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, ct));
            var existing = await repository.FindActiveHotelImageByHashAsync(hash, ct);
            if (existing is not null)
                return existing.Id;

            file.Position = 0;
            var fileId = Guid.NewGuid();
            var sanitized = FileNameSanitizer.Sanitize(fileName);
            var storageKey = $"{MediaPurposes.HotelImageOwnerId}/{fileId:N}/{sanitized}";
            var storedKeys = new List<string>();

            try
            {
                await storage.UploadAsync(file, storageKey, contentType, ct);
                storedKeys.Add(storageKey);

                var mediaFile = MediaFile.Create(
                    fileName,
                    contentType,
                    size,
                    storageKey,
                    MediaPurposes.HotelImageOwnerId,
                    MediaPurposes.HotelImage,
                    dimensions.Width,
                    dimensions.Height,
                    fileId);
                mediaFile.SetHotelImageLicense(source.Trim(), license.Trim(), attribution?.Trim(), hash);
                mediaFile.AddThumbnail(storageKey, dimensions.Width, dimensions.Height, HotelImageSizes.Original);
                mediaFile.MarkPublic();

                foreach (var (code, maxWidth) in TourImageSizes.All)
                {
                    file.Position = 0;
                    var resized = await images.ResizeWithinAsync(file, maxWidth, ct);
                    await using (resized.Content)
                    {
                        var previewKey = $"{storageKey}-preview-{code}";
                        await storage.UploadAsync(resized.Content, previewKey, resized.ContentType, ct);
                        storedKeys.Add(previewKey);
                        mediaFile.AddThumbnail(previewKey, resized.Width, resized.Height, code);
                    }
                }

                await repository.AddAsync(mediaFile, ct);
                try
                {
                    await repository.SaveChangesAsync(ct);
                }
                catch (Exception ex) when (IsUniqueConflict(ex))
                {
                    await CleanupAsync(storedKeys);
                    var winner = await repository.FindActiveHotelImageByHashAsync(hash, ct);
                    if (winner is not null)
                        return winner.Id;
                    throw;
                }

                return mediaFile.Id;
            }
            catch (Exception ex) when (ex is not ValidationException)
            {
                await CleanupAsync(storedKeys);
                logger.LogWarning(ex, "Hotel image upload failed for hash {ContentHash}", hash);
                throw;
            }
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static void ValidateMetadata(string source, string license, string? attribution)
    {
        if (string.IsNullOrWhiteSpace(source))
            throw Invalid("Источник обязателен.");
        if (string.IsNullOrWhiteSpace(license))
            throw Invalid("Лицензия обязательна.");
        if (HotelImageLicenses.RequiresAttribution(license) && string.IsNullOrWhiteSpace(attribution))
            throw Invalid("Для этой лицензии нужно указание авторства.");
    }

    private static async Task<long> CopyBoundedAsync(Stream content, string tempPath, CancellationToken ct)
    {
        await using var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[64 * 1024];
        long total = 0;
        while (true)
        {
            var read = await content.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
            if (read == 0)
                break;
            total += read;
            if (total > MediaPurposes.HotelImageMaxFileSizeBytes)
                throw Invalid("Файл больше 10 МБ.");
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
        }

        return total;
    }

    private async Task CleanupAsync(IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            try
            {
                await storage.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to delete hotel image object {StorageKey}", key);
            }
        }
    }

    private static bool IsUniqueConflict(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            var text = current.Message;
            if (text.Contains("unique", StringComparison.OrdinalIgnoreCase)
                || text.Contains("duplicate", StringComparison.OrdinalIgnoreCase)
                || text.Contains("23505", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static ValidationException Invalid(string message) =>
        new(new Dictionary<string, string[]> { ["file"] = [message] });

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}
