using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.Hosting;

/// <summary>
/// Создаёт строки источников из конфигурации Sources:&lt;code&gt; без записи ключей.
/// </summary>
public sealed class SourceCatalogSynchronizer(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    TimeProvider clock,
    ILogger<SourceCatalogSynchronizer> logger) : IHostedService
{
    private readonly DateTimeOffset _startedAt = clock.GetUtcNow();
    private CancellationTokenSource? _retry;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (await TrySyncSafeAsync(cancellationToken))
            return;

        _retry = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ = RetryAsync(_retry.Token);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _retry?.Cancel();
        return Task.CompletedTask;
    }

    private async Task RetryAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), clock, cancellationToken);
            if (await TrySyncSafeAsync(cancellationToken))
                return;
        }
    }

    private async Task<bool> TrySyncSafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await TrySyncAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Синхронизация источников будет повторена");
            return false;
        }
    }

    private async Task<bool> TrySyncAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        if (!await db.Database.CanConnectAsync(cancellationToken))
            return false;

        var pending = await db.Database.GetPendingMigrationsAsync(cancellationToken);
        if (pending.Any())
            return false;

        var stale = await db.Runs
            .Where(r => r.Status == RunStatuses.Running && r.StartedAt < _startedAt)
            .ToListAsync(cancellationToken);
        foreach (var run in stale)
        {
            run.Status = RunStatuses.Failed;
            run.FinishedAt = clock.GetUtcNow();
            run.ErrorKind = SourceErrorKinds.Unavailable;
            run.ErrorMessage = "Запуск прерван перезапуском сервиса.";
        }

        foreach (var section in configuration.GetSection("Sources").GetChildren())
        {
            var code = section.Key;
            if (string.IsNullOrWhiteSpace(code))
                continue;

            var existing = await db.Sources.Include(s => s.Schedules)
                .FirstOrDefaultAsync(s => s.Code == code, cancellationToken);
            if (existing is null)
            {
                existing = new Source
                {
                    Id = Guid.NewGuid(),
                    Code = code,
                    Kind = section["Kind"] ?? "demo",
                    AdapterType = section["AdapterType"] ?? code,
                    Name = section["Name"] ?? code,
                    Enabled = bool.TryParse(section["Enabled"], out var enabled) && enabled,
                    Priority = int.TryParse(section["Priority"], out var priority) ? priority : DefaultPriority(section["Kind"]),
                    PerMinuteLimit = int.TryParse(section["PerMinuteLimit"], out var limit) ? limit : 60,
                    MaxConcurrentSearches = int.TryParse(section["MaxConcurrentSearches"], out var concurrent) ? concurrent : 8,
                    DailyBudget = int.TryParse(section["DailyBudget"], out var budget) ? budget : 3000,
                    BudgetTimezone = SafeTimeZone(section["BudgetTimezone"])
                };
                db.Sources.Add(existing);
                AddDefaultSchedules(existing);
                logger.LogInformation("Источник {Source} зарегистрирован из конфигурации", code);
            }
            else
            {
                ApplyHistoricalDemoDefaults(existing, section);
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        var host = scope.ServiceProvider.GetRequiredService<ISourceHost>();
        await host.ReloadAsync(cancellationToken);
        return true;
    }

    private static int DefaultPriority(string? kind) => kind?.ToLowerInvariant() switch
    {
        "operator" => 10,
        "aggregator" => 50,
        _ => 90
    };

    /// <summary>
    /// Строки демо-источников, оставшиеся с прежними умолчаниями kind=demo и priority=90,
    /// получают Kind и Priority из конфигурации. Выбор администратора не перезаписывается.
    /// </summary>
    private static void ApplyHistoricalDemoDefaults(Source existing, IConfigurationSection section)
    {
        if (!string.Equals(existing.Kind, "demo", StringComparison.OrdinalIgnoreCase) || existing.Priority != 90)
            return;

        if (!string.IsNullOrWhiteSpace(section["Kind"]))
            existing.Kind = section["Kind"]!;
        if (int.TryParse(section["Priority"], out var priority))
            existing.Priority = priority;
    }

    private static string SafeTimeZone(string? timeZoneId)
    {
        var candidate = string.IsNullOrWhiteSpace(timeZoneId) ? "Europe/Moscow" : timeZoneId;
        try
        {
            _ = BudgetCalendar.Resolve(candidate);
            return candidate;
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return "Europe/Moscow";
        }
    }

    private void AddDefaultSchedules(Source source)
    {
        var now = clock.GetUtcNow();
        source.Schedules.Add(Daily(source.Id, JobKinds.Dictionaries, new TimeOnly(3, 0), now));
        source.Schedules.Add(Daily(source.Id, JobKinds.Hotels, new TimeOnly(3, 0), now));
        source.Schedules.Add(Interval(source.Id, JobKinds.PriceFrom, 360, now));
        source.Schedules.Add(Interval(source.Id, JobKinds.HotOffers, 60, now));
        source.Schedules.Add(Interval(source.Id, JobKinds.Health, 5, now));
    }

    private static SourceSchedule Daily(Guid sourceId, string kind, TimeOnly at, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        SourceId = sourceId,
        JobKind = kind,
        DailyAt = at,
        Enabled = true,
        NextRunAt = now
    };

    private static SourceSchedule Interval(Guid sourceId, string kind, int minutes, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        SourceId = sourceId,
        JobKind = kind,
        IntervalMinutes = minutes,
        Enabled = true,
        NextRunAt = now
    };
}
