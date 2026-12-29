using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.Search;

public sealed class SearchWorker(
    SearchWorkQueue queue,
    SearchService search,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<SearchWorker> logger) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var now = clock.GetUtcNow();
            var interrupted = await db.SearchSessions.AsNoTracking()
                .Where(s => s.Status == "running" && s.ExpiresAt > now)
                .OrderBy(s => s.CreatedAt)
                .Select(s => s.Id)
                .ToListAsync(cancellationToken);
            foreach (var id in interrupted)
                queue.Enqueue(id);
            if (interrupted.Count > 0)
                logger.LogInformation("Возобновлено прерванных поисков: {Count}.", interrupted.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Не удалось восстановить прерванные поиски после запуска.");
        }

        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await search.RecoverRunningAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Не удалось восстановить незавершённые поиски.");
        }

        await foreach (var sessionId in queue.Reader.ReadAllAsync(stoppingToken))
        {
            _ = Task.Run(() => RunAsync(sessionId, stoppingToken), stoppingToken);
        }
    }

    private async Task RunAsync(Guid sessionId, CancellationToken stoppingToken)
    {
        try
        {
            await search.RunSessionAsync(sessionId, stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Фоновый поиск {SearchId} остановился.", sessionId);
        }
    }
}
