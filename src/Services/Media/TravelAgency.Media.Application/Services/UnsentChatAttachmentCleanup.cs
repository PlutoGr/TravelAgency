using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Settings;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Interfaces;

namespace TravelAgency.Media.Application.Services;

/// <summary>
/// Удаляет вложения чата, которые не попали ни в одно сообщение и пролежали дольше срока хранения.
/// Другие назначения файлов не выбираются. Если Chat недоступен, проход ничего не удаляет.
/// Уже удалённая строка, на которую ссылается сообщение, байты не теряет, даже если ChatAttached = false.
/// </summary>
public sealed class UnsentChatAttachmentCleanup(
    IMediaFileRepository repository,
    IStorageService storage,
    IChatAttachmentLookup chat,
    TimeProvider time,
    IOptions<UnsentChatAttachmentCleanupSettings> options,
    ILogger<UnsentChatAttachmentCleanup> logger) : IUnsentChatAttachmentCleanup
{
    public async Task CleanupExpiredAsync(CancellationToken ct)
    {
        var settings = options.Value;
        var ttl = settings.Ttl <= TimeSpan.Zero ? TimeSpan.FromHours(24) : settings.Ttl;
        var batch = settings.BatchSize <= 0 ? 1 : settings.BatchSize;
        var cutoff = time.GetUtcNow() - ttl;

        await RetryUnpurgedAsync(batch, ct);

        for (var round = 0; round < 32; round++)
        {
            ct.ThrowIfCancellationRequested();
            var files = await repository.ListExpiredChatAttachmentsAsync(cutoff, batch, ct);
            if (files.Count == 0)
                return;

            IReadOnlySet<Guid> referenced;
            try
            {
                referenced = await chat.ListReferencedAsync(files.Select(file => file.Id).ToArray(), ct);
            }
            catch (ChatDirectoryUnavailableException ex)
            {
                logger.LogWarning(ex, "Уборка вложений чата отложена: Chat недоступен");
                return;
            }

            var stale = new List<MediaFile>();
            var bound = 0;
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                if (file.ChatAttached || referenced.Contains(file.Id))
                {
                    if (!file.ChatAttached)
                    {
                        await repository.BindChatAttachmentsAsync([file.Id], ct);
                        bound++;
                    }

                    continue;
                }

                stale.Add(file);
            }

            foreach (var file in stale)
            {
                ct.ThrowIfCancellationRequested();
                await TryDeleteAsync(file, cutoff, ct);
            }

            if (bound == 0 || files.Count < batch)
                return;
        }
    }

    private async Task TryDeleteAsync(MediaFile file, DateTimeOffset cutoff, CancellationToken ct)
    {
        IReadOnlySet<Guid> referenced;
        try
        {
            referenced = await chat.ListReferencedAsync([file.Id], ct);
        }
        catch (ChatDirectoryUnavailableException ex)
        {
            logger.LogWarning(ex, "Удаление вложения {MediaId} отложено: Chat недоступен", file.Id);
            return;
        }

        if (referenced.Contains(file.Id))
        {
            await repository.BindChatAttachmentsAsync([file.Id], ct);
            return;
        }

        if (!await repository.TryMarkUnattachedChatDeletedAsync(file.Id, cutoff, ct))
            return;

        var current = await repository.ReloadByIdAsync(file.Id, ct) ?? file;
        await PurgeBytesAsync(current, file, ct);
    }

    private async Task RetryUnpurgedAsync(int batch, CancellationToken ct)
    {
        for (var round = 0; round < 32; round++)
        {
            ct.ThrowIfCancellationRequested();
            var leftover = await repository.ListDeletedUnpurgedChatAttachmentsAsync(batch, ct);
            if (leftover.Count == 0)
                return;

            IReadOnlySet<Guid> referenced;
            try
            {
                referenced = await chat.ListReferencedAsync(leftover.Select(file => file.Id).ToArray(), ct);
            }
            catch (ChatDirectoryUnavailableException ex)
            {
                logger.LogWarning(ex, "Повторная очистка удалённых вложений отложена: Chat недоступен");
                return;
            }

            var kept = leftover.Where(file => referenced.Contains(file.Id)).Select(file => file.Id).ToArray();
            if (kept.Length > 0)
                await repository.MarkDeletedChatAttachmentsAsync(kept, ct);

            foreach (var file in leftover)
            {
                ct.ThrowIfCancellationRequested();
                if (referenced.Contains(file.Id))
                    continue;

                var current = await repository.ReloadByIdAsync(file.Id, ct) ?? file;
                await PurgeBytesAsync(current, file, ct);
            }

            if (leftover.Count < batch)
                return;
        }
    }

    private async Task PurgeBytesAsync(MediaFile current, MediaFile snapshot, CancellationToken ct)
    {
        var failed = false;
        foreach (var key in StorageKeys(current).Concat(StorageKeys(snapshot)).Distinct(StringComparer.Ordinal))
        {
            try
            {
                await storage.DeleteAsync(key, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed = true;
                logger.LogWarning(ex, "Объект {StorageKey} вложения {MediaId} не удалён", key, current.Id);
            }
        }

        if (!failed)
            await repository.ForgetDeletedChatBytesAsync(current.Id, $"purged/{current.Id:N}", ct);
    }

    internal static IReadOnlyList<string> StorageKeys(MediaFile file)
    {
        var keys = new List<string>();
        Add(keys, file.StorageKey);
        foreach (var thumb in file.Thumbnails)
            Add(keys, thumb.StorageKey);

        if (!string.IsNullOrWhiteSpace(file.StorageKey)
            && !file.StorageKey.StartsWith("quarantine/", StringComparison.Ordinal)
            && !file.StorageKey.StartsWith("purged/", StringComparison.Ordinal))
        {
            Add(keys, "quarantine/" + file.StorageKey);
        }

        return keys;
    }

    private static void Add(List<string> keys, string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;

        if (!keys.Contains(key, StringComparer.Ordinal))
            keys.Add(key);
    }
}
