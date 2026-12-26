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
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        if (!await db.Database.CanConnectAsync(cancellationToken))
            return;

        var pending = await db.Database.GetPendingMigrationsAsync(cancellationToken);
        if (pending.Any())
            return;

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
                    Priority = int.TryParse(section["Priority"], out var priority) ? priority : 90,
                    PerMinuteLimit = int.TryParse(section["PerMinuteLimit"], out var limit) ? limit : 60,
                    MaxConcurrentSearches = int.TryParse(section["MaxConcurrentSearches"], out var concurrent) ? concurrent : 8,
                    DailyBudget = int.TryParse(section["DailyBudget"], out var budget) ? budget : 3000,
                    BudgetTimezone = section["BudgetTimezone"] ?? "Europe/Moscow"
                };
                db.Sources.Add(existing);
                AddDefaultSchedules(existing);
                logger.LogInformation("Источник {Source} зарегистрирован из конфигурации", code);
            }
            else if (bool.TryParse(section["Enabled"], out var enabled))
            {
                existing.Enabled = enabled;
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        var host = scope.ServiceProvider.GetRequiredService<ISourceHost>();
        await host.ReloadAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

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
