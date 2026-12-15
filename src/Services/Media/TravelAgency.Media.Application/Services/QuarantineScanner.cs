using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Settings;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Interfaces;

namespace TravelAgency.Media.Application.Services;

public sealed class QuarantineScanner(
    IMediaFileRepository repository,
    IStorageService storage,
    IImageProcessingService images,
    IAntivirusScanner antivirus,
    TimeProvider time,
    IOptions<QuarantineScanSettings> options,
    ILogger<QuarantineScanner> logger) : IQuarantineScanner
{
    public async Task ScanPendingAsync(CancellationToken ct)
    {
        var settings = options.Value;
        var now = time.GetUtcNow();
        var delay = settings.RetryDelay < TimeSpan.Zero ? TimeSpan.Zero : settings.RetryDelay;
        var batch = settings.BatchSize <= 0 ? 1 : settings.BatchSize;
        var ids = await repository.ListDueScanIdsAsync(now, delay, batch, ct);

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            if (!await repository.TryClaimScanAsync(id, now, delay, ct))
                continue;

            var file = await repository.GetByIdAsync(id, ct);
            if (file is null || !string.Equals(file.ScanStatus, ScanStatuses.Pending, StringComparison.Ordinal))
                continue;

            await ScanClaimedAsync(file, settings, ct);
        }
    }

    private async Task ScanClaimedAsync(MediaFile file, QuarantineScanSettings settings, CancellationToken ct)
    {
        MemoryStream? local = null;
        try
        {
            await using (var remote = await storage.DownloadAsync(file.StorageKey, ct))
            {
                local = new MemoryStream();
                await remote.CopyToAsync(local, ct);
            }

            local.Position = 0;
            var result = await antivirus.ScanAsync(local, ct);
            if (result.Verdict == AntivirusVerdict.Infected)
            {
                await BlockAsync(file, ct);
                return;
            }

            if (result.Verdict != AntivirusVerdict.Clean)
            {
                logger.LogWarning(
                    "Проверка файла {MediaId} отложена: антивирус недоступен или ответил ошибкой",
                    file.Id);
                return;
            }

            local.Position = 0;
            await AcceptAsync(file, local, settings, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Проверка файла {MediaId} отложена из-за ошибки", file.Id);
        }
        finally
        {
            if (local is not null)
                await local.DisposeAsync();
        }
    }

    private async Task BlockAsync(MediaFile file, CancellationToken ct)
    {
        var quarantineKey = file.StorageKey;
        await storage.DeleteAsync(quarantineKey, ct);
        file.MarkScanBlocked();
        await repository.SaveChangesAsync(ct);
    }

    private async Task AcceptAsync(
        MediaFile file,
        MemoryStream local,
        QuarantineScanSettings settings,
        CancellationToken ct)
    {
        var quarantineKey = file.StorageKey;
        var cleanKey = quarantineKey.StartsWith("quarantine/", StringComparison.Ordinal)
            ? quarantineKey["quarantine/".Length..]
            : quarantineKey;

        local.Position = 0;
        await storage.UploadAsync(local, cleanKey, file.ContentType, ct);

        var previewReady = false;
        if (MediaReadPolicy.IsSafeImage(file.ContentType))
        {
            try
            {
                local.Position = 0;
                var width = settings.PreviewWidth > 0 ? settings.PreviewWidth : 200;
                var preview = await images.ResizeWithinAsync(local, width, ct);
                await using (preview.Content)
                {
                    var previewKey = $"{cleanKey}-preview-{MediaPurposes.ChatPreviewSize}";
                    await storage.UploadAsync(preview.Content, previewKey, preview.ContentType, ct);
                    file.AddThumbnail(previewKey, preview.Width, preview.Height, MediaPurposes.ChatPreviewSize);
                    previewReady = true;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Миниатюра файла {MediaId} не собрана", file.Id);
            }
        }

        if (!previewReady)
            file.NoteNotAnImage();

        file.MarkScanClean(cleanKey);
        await repository.SaveChangesAsync(ct);

        try
        {
            await storage.DeleteAsync(quarantineKey, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Карантин файла {MediaId} не удалён после переноса", file.Id);
        }
    }
}
