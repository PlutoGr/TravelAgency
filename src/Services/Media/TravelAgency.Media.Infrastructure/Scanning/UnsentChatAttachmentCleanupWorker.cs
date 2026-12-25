using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Settings;

namespace TravelAgency.Media.Infrastructure.Scanning;

public sealed class UnsentChatAttachmentCleanupWorker(
    IServiceScopeFactory scopes,
    TimeProvider time,
    IOptions<UnsentChatAttachmentCleanupSettings> options,
    ILogger<UnsentChatAttachmentCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
            return;

        var pause = settings.PollInterval <= TimeSpan.Zero ? TimeSpan.FromHours(1) : settings.PollInterval;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var cleanup = scope.ServiceProvider.GetRequiredService<IUnsentChatAttachmentCleanup>();
                await cleanup.CleanupExpiredAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Проход уборки вложений чата не выполнен");
            }

            try
            {
                await Task.Delay(pause, time, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
