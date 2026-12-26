using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.Hosting;

public sealed class SourceAdminStore(SupplierDbContext db, TimeProvider clock, ISourceCredentialReader credentials)
    : ISourceAdminStore
{
    public async Task<IReadOnlyList<SourceAdminDto>> ListSourcesAsync(CancellationToken cancellationToken)
    {
        var sources = await db.Sources.AsNoTracking()
            .Include(s => s.Schedules)
            .OrderBy(s => s.Priority).ThenBy(s => s.Code)
            .ToListAsync(cancellationToken);

        var result = new List<SourceAdminDto>(sources.Count);
        foreach (var source in sources)
            result.Add(await MapAsync(source, cancellationToken));
        return result;
    }

    public async Task<SourceAdminDto> UpdateSourceAsync(Guid id, UpdateSourceRequest request, CancellationToken cancellationToken)
    {
        var source = await db.Sources.Include(s => s.Schedules).FirstOrDefaultAsync(s => s.Id == id, cancellationToken)
            ?? throw new NotFoundException("Источник не найден.");

        if (request.Enabled is { } enabled)
            source.Enabled = enabled;
        if (request.Priority is { } priority)
            source.Priority = priority;
        if (request.PerMinuteLimit is { } perMinute)
        {
            if (perMinute < 1)
                throw new AppValidationException("Лимит запросов в минуту должен быть больше нуля.");
            source.PerMinuteLimit = perMinute;
        }

        if (request.MaxConcurrentSearches is { } concurrent)
        {
            if (concurrent < 1)
                throw new AppValidationException("Число одновременных поисков должно быть больше нуля.");
            source.MaxConcurrentSearches = concurrent;
        }

        if (request.DailyBudget is { } budget)
        {
            if (budget < 1)
                throw new AppValidationException("Суточный бюджет должен быть больше нуля.");
            source.DailyBudget = budget;
        }

        if (request.BudgetShares is { } shares)
        {
            if (shares.Visitors + shares.Background + shares.Actualization != 100
                || shares.Visitors < 0 || shares.Background < 0 || shares.Actualization < 0)
                throw new AppValidationException("Доли бюджета должны быть неотрицательными и в сумме давать 100.");
            source.BudgetShares = BudgetSharesParser.Serialize(new BudgetShares(shares.Visitors, shares.Background, shares.Actualization));
        }

        if (request.BudgetTimezone is { } tz)
        {
            try
            {
                _ = BudgetCalendar.Resolve(tz);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                throw new AppValidationException("Неизвестный часовой пояс бюджета.");
            }

            source.BudgetTimezone = tz;
        }

        if (request.Schedules is not null)
        {
            foreach (var item in request.Schedules)
            {
                if (!JobKinds.IsKnown(item.JobKind))
                    throw new AppValidationException("Неизвестный вид задачи.");
                var schedule = source.Schedules.FirstOrDefault(s => s.JobKind == item.JobKind);
                if (schedule is null)
                {
                    schedule = new SourceSchedule { Id = Guid.NewGuid(), SourceId = source.Id, JobKind = item.JobKind };
                    source.Schedules.Add(schedule);
                    db.SourceSchedules.Add(schedule);
                }

                schedule.Enabled = item.Enabled;
                schedule.IntervalMinutes = item.IntervalMinutes;
                if (string.IsNullOrWhiteSpace(item.DailyAt))
                {
                    schedule.DailyAt = null;
                }
                else if (!TimeOnly.TryParse(item.DailyAt, CultureInfo.InvariantCulture, out var dailyAt))
                {
                    throw new AppValidationException("Некорректное время ежедневного запуска.");
                }
                else
                {
                    schedule.DailyAt = dailyAt;
                }

                schedule.NextRunAt = SourceScheduleClock.NextRun(
                    schedule.IntervalMinutes, schedule.DailyAt, source.BudgetTimezone, clock.GetUtcNow());
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return await MapAsync(source, cancellationToken);
    }

    public async Task<SourceRunListDto> ListRunsAsync(Guid? sourceId, string? status, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Runs.AsNoTracking().AsQueryable();
        if (sourceId is { } id)
            query = query.Where(r => r.SourceId == id);
        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(r => r.Status == status);

        var total = await query.CountAsync(cancellationToken);
        var runs = await query.OrderByDescending(r => r.StartedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var codes = await db.Sources.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Code, cancellationToken);
        var items = runs.Select(r => new SourceRunDto(
            r.Id, r.SourceId, codes.GetValueOrDefault(r.SourceId, string.Empty), r.JobKind,
            r.StartedAt, r.FinishedAt, r.Status, r.ItemsIn, r.ItemsUpserted, r.RequestsUsed,
            r.ErrorKind, StripSecrets(codes.GetValueOrDefault(r.SourceId), r.ErrorMessage))).ToList();

        return new SourceRunListDto(items, total, page, pageSize);
    }

    public async Task<AdminMetricsDto> GetMetricsAsync(CancellationToken cancellationToken)
    {
        var sources = await db.Sources.AsNoTracking().OrderBy(s => s.Code).ToListAsync(cancellationToken);
        var metrics = new List<SourceMetricsDto>();
        var runsSucceeded = 0;
        var runsFailed = 0;
        var requestsUsed = 0;
        string dayLabel = string.Empty;

        foreach (var source in sources)
        {
            var day = BudgetCalendar.LocalDay(clock, source.BudgetTimezone);
            if (dayLabel.Length == 0)
                dayLabel = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var start = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), BudgetCalendar.Resolve(source.BudgetTimezone));
            var end = start.AddDays(1);
            var runs = await db.Runs.AsNoTracking()
                .Where(r => r.SourceId == source.Id && r.StartedAt >= start && r.StartedAt < end)
                .ToListAsync(cancellationToken);

            runsSucceeded += runs.Count(r => r.Status == RunStatuses.Succeeded);
            runsFailed += runs.Count(r => r.Status == RunStatuses.Failed);
            requestsUsed += runs.Sum(r => r.RequestsUsed);

            var used = await db.SourceBudgetDays.AsNoTracking()
                .Where(b => b.SourceId == source.Id && b.Day == day)
                .ToListAsync(cancellationToken);

            metrics.Add(new SourceMetricsDto(
                source.Code,
                runs.Sum(r => r.RequestsUsed),
                runs.Count(r => r.Status == RunStatuses.Failed),
                used.FirstOrDefault(x => x.Share == BudgetShareNames.Visitors)?.Used ?? 0,
                used.FirstOrDefault(x => x.Share == BudgetShareNames.Background)?.Used ?? 0,
                used.FirstOrDefault(x => x.Share == BudgetShareNames.Actualization)?.Used ?? 0,
                null));
        }

        return new AdminMetricsDto(dayLabel, metrics, runsSucceeded, runsFailed, requestsUsed);
    }

    private async Task<SourceAdminDto> MapAsync(Source source, CancellationToken cancellationToken)
    {
        var shares = BudgetSharesParser.Parse(source.BudgetShares);
        var day = BudgetCalendar.LocalDay(clock, source.BudgetTimezone);
        var used = await db.SourceBudgetDays.AsNoTracking()
            .Where(b => b.SourceId == source.Id && b.Day == day)
            .ToListAsync(cancellationToken);

        var budget = new SourceBudgetStateDto(
            day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            source.DailyBudget,
            used.FirstOrDefault(x => x.Share == BudgetShareNames.Visitors)?.Used ?? 0,
            used.FirstOrDefault(x => x.Share == BudgetShareNames.Background)?.Used ?? 0,
            used.FirstOrDefault(x => x.Share == BudgetShareNames.Actualization)?.Used ?? 0,
            shares.LimitOf(BudgetShareNames.Visitors, source.DailyBudget),
            shares.LimitOf(BudgetShareNames.Background, source.DailyBudget),
            shares.LimitOf(BudgetShareNames.Actualization, source.DailyBudget));

        var schedules = source.Schedules
            .OrderBy(s => s.JobKind)
            .Select(s => new SourceScheduleDto(
                s.Id, s.JobKind, s.IntervalMinutes,
                s.DailyAt?.ToString("HH:mm", CultureInfo.InvariantCulture),
                s.Enabled, s.NextRunAt))
            .ToList();

        return new SourceAdminDto(
            source.Id, source.Code, source.Kind, source.AdapterType, source.Name, source.Enabled, source.Priority,
            source.PerMinuteLimit, source.MaxConcurrentSearches, source.DailyBudget,
            new BudgetShareDto(shares.Visitors, shares.Background, shares.Actualization),
            source.BudgetTimezone, source.DisabledUntil,
            source.DisabledUntil is { } until && until > clock.GetUtcNow(),
            budget, schedules);
    }

    private string? StripSecrets(string? sourceCode, string? message)
    {
        if (sourceCode is null || message is null)
            return message;
        return credentials.ContainsSecret(sourceCode, message) ? "сообщение скрыто" : message;
    }
}
