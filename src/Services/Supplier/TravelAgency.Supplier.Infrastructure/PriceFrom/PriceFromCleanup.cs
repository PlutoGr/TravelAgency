using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TravelAgency.Supplier.Domain.PriceFrom;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.PriceFrom;

public sealed class PriceFromCleanup(IServiceScopeFactory scopes, TimeProvider clock, SupplierMetrics metrics)
{
    public async Task DeletePastWeeksAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var currentMonday = PriceFromRules.CurrentWeekStart(clock);
        await db.PriceFromSnapshots.Where(s => s.WeekStart < currentMonday).ExecuteDeleteAsync(cancellationToken);

        var now = clock.GetUtcNow();
        var total = await db.PriceFromSnapshots.CountAsync(cancellationToken);
        var expired = total == 0
            ? 0
            : await db.PriceFromSnapshots.CountAsync(s => s.ExpiresAt <= now, cancellationToken);
        metrics.SetPriceFromExpiredRatio(total == 0 ? 0 : (double)expired / total);
    }
}

public sealed class PriceFromCleanupWorker(
    PriceFromCleanup cleanup,
    TimeProvider clock,
    ILogger<PriceFromCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await cleanup.DeletePastWeeksAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Сбой очистки слепков «цена от»");
            }

            try
            {
                await Task.Delay(TimeSpan.FromHours(1), clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
