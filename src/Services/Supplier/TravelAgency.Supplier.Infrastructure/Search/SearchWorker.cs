using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TravelAgency.Supplier.Application.Search;

namespace TravelAgency.Supplier.Infrastructure.Search;

public sealed class SearchWorker(
    SearchWorkQueue queue,
    SearchService search,
    ILogger<SearchWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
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
