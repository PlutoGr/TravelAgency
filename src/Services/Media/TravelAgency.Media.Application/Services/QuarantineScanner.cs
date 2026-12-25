using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Settings;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Domain.Interfaces;

namespace TravelAgency.Media.Application.Services;

public sealed class QuarantineScanner(
    IMediaFileRepository repository,
    IStorageService storage,
    IImageProcessingService images,
    IAntivirusScanner antivirus,
    TimeProvider time,
    IOptions<QuarantineScanSettings> options,
    IOptions<ClamAvSettings> clamAv,
    ILogger<QuarantineScanner> logger) : IQuarantineScanner
{
    public async Task ScanPendingAsync(CancellationToken ct)
    {
        var settings = options.Value;
        var delay = settings.RetryDelay < TimeSpan.Zero ? TimeSpan.Zero : settings.RetryDelay;
        var hold = clamAv.Value.ScanTimeout < TimeSpan.Zero ? TimeSpan.Zero : clamAv.Value.ScanTimeout;
        var batch = settings.BatchSize <= 0 ? 1 : settings.BatchSize;
        var ids = await repository.ListDueScanIdsAsync(time.GetUtcNow(), delay, batch, ct);

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            var claimedAt = time.GetUtcNow();
            if (!await repository.TryClaimScanAsync(id, claimedAt, delay, LeaseUntil(claimedAt, hold, delay), ct))
                continue;

            var file = await repository.GetByIdAsync(id, ct);
            if (file is null || !string.Equals(file.ScanStatus, ScanStatuses.Pending, StringComparison.Ordinal))
                continue;

            await ScanClaimedAsync(file, settings, hold, delay, ct);
        }

        await PurgeBlockedAsync(batch, ct);
    }

    private async Task ScanClaimedAsync(
        MediaFile file,
        QuarantineScanSettings settings,
        TimeSpan hold,
        TimeSpan delay,
        CancellationToken ct)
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
                await BlockAsync(file, hold, delay, ct);
                return;
            }

            if (result.Verdict != AntivirusVerdict.Clean)
            {
                logger.LogWarning(
                    "Проверка файла {MediaId} отложена: антивирус недоступен или ответил ошибкой",
                    file.Id);
                await repository.DeferScanAsync(file.Id, time.GetUtcNow(), ct);
                return;
            }

            local.Position = 0;
            await AcceptAsync(file, local, settings, hold, delay, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Проверка файла {MediaId} отложена из-за ошибки", file.Id);
            await repository.DeferScanAsync(file.Id, time.GetUtcNow(), ct);
        }
        finally
        {
            if (local is not null)
                await local.DisposeAsync();
        }
    }

    private async Task BlockAsync(MediaFile file, TimeSpan hold, TimeSpan delay, CancellationToken ct)
    {
        if (!await RenewLeaseAsync(file.Id, hold, delay, ct))
            return;

        var quarantineKey = file.StorageKey;
        if (!await repository.TryMarkScanBlockedAsync(file.Id, ct))
            return;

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
            logger.LogWarning(ex, "Карантин заблокированного файла {MediaId} не удалён", file.Id);
        }
    }

    private async Task AcceptAsync(
        MediaFile file,
        MemoryStream local,
        QuarantineScanSettings settings,
        TimeSpan hold,
        TimeSpan delay,
        CancellationToken ct)
    {
        if (!await RenewLeaseAsync(file.Id, hold, delay, ct))
            return;

        var quarantineKey = file.StorageKey;
        var cleanKey = quarantineKey.StartsWith("quarantine/", StringComparison.Ordinal)
            ? quarantineKey["quarantine/".Length..]
            : quarantineKey;

        local.Position = 0;
        await storage.UploadAsync(local, cleanKey, file.ContentType, ct);

        List<(string Key, int Width, int Height, string SizeCode)>? previews = null;
        var decoded = false;
        if (MediaReadPolicy.IsSafeImage(file.ContentType)
            && !MediaReadPolicy.HasDangerousExtension(file.OriginalFileName))
        {
            try
            {
                local.Position = 0;
                var width = settings.PreviewWidth > 0 ? settings.PreviewWidth : 200;
                var resized = await images.ResizeWithinAsync(local, width, settings.MaxCanvasPixels, ct);
                decoded = true;
                previews = [];
                await using (resized.Content)
                {
                    var previewKey = $"{cleanKey}-preview-{MediaPurposes.ChatPreviewSize}";
                    await storage.UploadAsync(resized.Content, previewKey, resized.ContentType, ct);
                    previews.Add((previewKey, resized.Width, resized.Height, MediaPurposes.ChatPreviewSize));
                }

                var largeWidth = settings.PreviewLargeWidth > 0 ? settings.PreviewLargeWidth : 800;
                if (largeWidth > width)
                {
                    local.Position = 0;
                    var oriented = await images.GetOrientedDimensionsAsync(local, settings.MaxCanvasPixels, ct);
                    if (oriented.Width > largeWidth)
                    {
                        local.Position = 0;
                        var large = await images.ResizeWithinAsync(local, largeWidth, settings.MaxCanvasPixels, ct);
                        await using (large.Content)
                        {
                            var largeKey = $"{cleanKey}-preview-{MediaPurposes.ChatPreviewLargeSize}";
                            await storage.UploadAsync(large.Content, largeKey, large.ContentType, ct);
                            previews.Add((largeKey, large.Width, large.Height, MediaPurposes.ChatPreviewLargeSize));
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (!decoded)
            {
                logger.LogWarning(ex, "Миниатюра файла {MediaId} не собрана", file.Id);
            }
        }

        if (previews is null || previews.Count == 0)
            file.NoteNotAnImage();

        if (!await repository.TryMarkScanCleanAsync(
                file,
                cleanKey,
                previews,
                ct))
        {
            await DeleteLostCleanCopyAsync(file.Id, cleanKey, previews, ct);
            return;
        }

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

    private async Task DeleteLostCleanCopyAsync(
        Guid id,
        string cleanKey,
        IReadOnlyList<(string Key, int Width, int Height, string SizeCode)>? previews,
        CancellationToken ct)
    {
        var current = await repository.GetByIdAsync(id, ct);
        if (current is not null
            && current.Status == MediaFileStatus.Active
            && (string.Equals(current.ScanStatus, ScanStatuses.Clean, StringComparison.Ordinal)
                || string.Equals(current.ScanStatus, ScanStatuses.Pending, StringComparison.Ordinal)))
            return;

        await storage.DeleteAsync(cleanKey, ct);
        if (previews is null)
            return;

        foreach (var preview in previews)
            await storage.DeleteAsync(preview.Key, ct);
    }

    private async Task PurgeBlockedAsync(int limit, CancellationToken ct)
    {
        var stuck = await repository.ListBlockedQuarantineAsync(limit, ct);
        foreach (var (id, storageKey) in stuck)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await storage.DeleteAsync(storageKey, ct);
                await repository.ForgetBlockedBytesAsync(id, $"purged/{id:N}", ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Карантин заблокированного файла {MediaId} не удалён", id);
            }
        }
    }

    private Task<bool> RenewLeaseAsync(Guid id, TimeSpan hold, TimeSpan delay, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        return repository.TryRenewScanLeaseAsync(id, LeaseUntil(now, hold, delay), ct);
    }

    private static DateTimeOffset LeaseUntil(DateTimeOffset now, TimeSpan hold, TimeSpan delay)
    {
        var leaseUntil = now + hold - delay;
        return leaseUntil < now ? now : leaseUntil;
    }
}
