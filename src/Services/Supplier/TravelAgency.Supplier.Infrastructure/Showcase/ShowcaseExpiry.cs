using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Showcase;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.Showcase;

public sealed class ShowcaseExpiry(IServiceScopeFactory scopes, TimeProvider clock)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var sources = await db.Sources.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var ids = await db.ShowcaseDirections
            .Where(d => d.Enabled && d.ValidUntil != null)
            .Select(d => d.Id)
            .ToListAsync(cancellationToken);

        var now = clock.GetUtcNow();
        foreach (var id in ids)
        {
            var direction = await db.ShowcaseDirections.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
            if (direction is null)
                continue;
            await db.Entry(direction).ReloadAsync(cancellationToken);
            if (!direction.Enabled)
                continue;

            var today = LocalDay(direction, sources);
            if (!ShowcaseDirectionRules.IsExpired(direction.ValidUntil, today))
                continue;

            var before = Snapshot(direction);
            direction.Enabled = false;
            direction.UpdatedAt = now;
            direction.UpdatedBy = null;
            db.ShowcaseDirectionLogs.Add(new ShowcaseDirectionLog
            {
                Id = Guid.NewGuid(),
                DirectionId = direction.Id,
                At = now,
                ActorId = null,
                ActorRole = "system",
                Action = "expired",
                Details = System.Text.Json.JsonSerializer.Serialize(new { before, after = Snapshot(direction) })
            });
        }

        var cutoff = now.AddYears(-1);
        await db.ShowcaseDirectionLogs.Where(row => row.At < cutoff).ExecuteDeleteAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    private DateOnly LocalDay(ShowcaseDirection direction, IReadOnlyDictionary<Guid, Source> sources)
    {
        var zone = ShowcaseDirectionRules.DefaultTimeZone;
        if (direction.SourceId is { } sourceId && sources.TryGetValue(sourceId, out var source))
            zone = source.BudgetTimezone;
        return BudgetCalendar.LocalDay(clock, zone);
    }

    private static object Snapshot(ShowcaseDirection direction) => new
    {
        direction.Id,
        direction.SourceId,
        direction.CountryId,
        direction.DepartureCityId,
        direction.ResortId,
        direction.DepartureFrom,
        direction.DepartureTo,
        direction.Enabled,
        direction.ValidUntil,
        direction.Position,
        direction.Origin,
        direction.Note
    };
}

public sealed class ShowcaseExpiryWorker(
    ShowcaseExpiry expiry,
    TimeProvider clock,
    ILogger<ShowcaseExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await expiry.RunAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Сбой автоотключения направлений витрины");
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
