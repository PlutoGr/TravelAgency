using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.Search;

public sealed class SearchCleanupWorker(IServiceScopeFactory scopes, TimeProvider clock) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
                var now = clock.GetUtcNow();
                var expired = await db.SearchSessions.Where(s => s.ExpiresAt <= now).Select(s => s.Id).ToListAsync(stoppingToken);
                if (expired.Count > 0)
                {
                    await db.SearchOffers.Where(o => expired.Contains(o.SessionId)).ExecuteDeleteAsync(stoppingToken);
                    await db.SearchSessions.Where(s => expired.Contains(s.Id)).ExecuteDeleteAsync(stoppingToken);
                }
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(1), clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
