using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.Hosting;

public sealed class SourceSchedulerWorker(
    IServiceScopeFactory scopes,
    ISourceHost host,
    ISourceRegistry registry,
    TimeProvider clock,
    IOptions<SourceHostOptions> options,
    ILogger<SourceSchedulerWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync(stoppingToken);
                await CleanupRunsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Сбой планировщика источников");
            }

            await Task.Delay(TimeSpan.FromSeconds(15), clock, stoppingToken);
        }
    }

    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var now = clock.GetUtcNow();
        var due = await db.SourceSchedules
            .Include(s => s.Source)
            .Where(s => s.Enabled && s.Source!.Enabled && (s.NextRunAt == null || s.NextRunAt <= now))
            .ToListAsync(cancellationToken);

        foreach (var schedule in due)
        {
            var source = schedule.Source!;
            var adapter = registry.FindAdapter(source.AdapterType);
            if (schedule.JobKind == JobKinds.HotOffers
                && adapter is not null
                && !adapter.Capabilities.HasFlag(SourceCapabilities.HotOffers))
            {
                schedule.NextRunAt = NextRun(schedule, source.BudgetTimezone, now);
                continue;
            }

            if (schedule.JobKind == JobKinds.PriceFrom
                && adapter is not null
                && !adapter.Capabilities.HasFlag(SourceCapabilities.PriceList)
                && !adapter.Capabilities.HasFlag(SourceCapabilities.OnlineSearch))
            {
                schedule.NextRunAt = NextRun(schedule, source.BudgetTimezone, now);
                continue;
            }

            try
            {
                await host.StartRunAsync(source.Id, schedule.JobKind, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogInformation("Плановый запуск {Job} источника {Source} не начат: {Reason}",
                    schedule.JobKind, source.Code, ex.GetType().Name);
            }

            schedule.NextRunAt = NextRun(schedule, source.BudgetTimezone, now);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private DateTimeOffset NextRun(Domain.Entities.SourceSchedule schedule, string timeZoneId, DateTimeOffset now)
    {
        if (schedule.DailyAt is { } dailyAt)
        {
            var zone = BudgetCalendar.Resolve(timeZoneId);
            var local = TimeZoneInfo.ConvertTime(now, zone);
            var nextLocal = local.Date.Add(dailyAt.ToTimeSpan());
            if (nextLocal <= local.DateTime)
                nextLocal = nextLocal.AddDays(1);
            return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(nextLocal, DateTimeKind.Unspecified), zone);
        }

        var minutes = schedule.IntervalMinutes is > 0 ? schedule.IntervalMinutes.Value : 60;
        return now.AddMinutes(minutes);
    }

    private async Task CleanupRunsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var cutoff = clock.GetUtcNow().AddDays(-options.Value.RunRetentionDays);
        await db.Runs.Where(r => r.StartedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
    }
}
