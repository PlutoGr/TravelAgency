using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Application.Showcase;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.PriceFrom;
using TravelAgency.Supplier.Domain.Showcase;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Supplier.Infrastructure.Showcase;

public sealed class ShowcaseStore(
    SupplierDbContext db,
    TimeProvider clock,
    ICurrentUserService currentUser) : IShowcaseStore
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public async Task<ShowcaseDirectionListDto> ListAsync(CancellationToken cancellationToken)
    {
        var directions = await db.ShowcaseDirections.AsNoTracking()
            .OrderBy(d => d.Position)
            .ThenBy(d => d.Id)
            .ToListAsync(cancellationToken);
        var sources = await db.Sources.AsNoTracking().ToListAsync(cancellationToken);
        var items = await MapManyAsync(directions, sources, cancellationToken);
        var budgets = await BudgetsAsync(sources, cancellationToken);
        return new ShowcaseDirectionListDto(items, budgets);
    }

    public async Task<ShowcaseDirectionDto> CreateAsync(
        CreateDirectionRequest request, string origin, CancellationToken cancellationToken)
    {
        await ValidateDictionariesAsync(request.SourceId, request.CountryId, request.DepartureCityId, request.ResortId, cancellationToken);
        var today = await TodayAsync(request.SourceId, cancellationToken);
        var range = ShowcaseDirectionRules.ResolveDepartureRange(request.DepartureFrom, request.DepartureTo, today);
        ThrowIfInvalid(range.From, range.To, request.Note);
        var enabled = request.Enabled ?? true;
        if (enabled && ShowcaseDirectionRules.IsExpired(request.ValidUntil, today))
            throw new ConflictException("Нельзя включить направление с прошедшим сроком. Продлите или уберите дату «актуально до».");

        var now = clock.GetUtcNow();
        var position = await db.ShowcaseDirections.Select(d => (int?)d.Position).MaxAsync(cancellationToken) ?? 0;
        var direction = new ShowcaseDirection
        {
            Id = Guid.NewGuid(),
            SourceId = request.SourceId,
            CountryId = request.CountryId,
            DepartureCityId = request.DepartureCityId,
            ResortId = request.ResortId,
            DepartureFrom = range.From,
            DepartureTo = range.To,
            Enabled = enabled,
            ValidUntil = request.ValidUntil,
            Position = position + 1,
            Origin = origin,
            Note = NormalizeNote(request.Note),
            CreatedBy = ActorId(),
            CreatedAt = now,
            UpdatedBy = ActorId(),
            UpdatedAt = now
        };

        db.ShowcaseDirections.Add(direction);
        AddLog(direction.Id, "created", null, direction);
        await SaveOrConflictAsync(cancellationToken);
        return await MapOneAsync(direction.Id, cancellationToken);
    }

    public async Task<ShowcaseDirectionDto> UpdateAsync(Guid id, UpdateDirectionRequest request, CancellationToken cancellationToken)
    {
        var direction = await db.ShowcaseDirections.FirstOrDefaultAsync(d => d.Id == id, cancellationToken)
            ?? throw new NotFoundException("Направление не найдено.");
        await ValidateDictionariesAsync(direction.SourceId, direction.CountryId, direction.DepartureCityId, request.ResortId, cancellationToken);
        var departureFrom = request.DepartureFrom!.Value;
        var departureTo = request.DepartureTo!.Value;
        var enabled = request.Enabled!.Value;
        ThrowIfInvalid(departureFrom, departureTo, request.Note);

        var today = await TodayAsync(direction.SourceId, cancellationToken);
        var expiredAfter = ShowcaseDirectionRules.IsExpired(request.ValidUntil, today);
        if (enabled && expiredAfter)
            throw new ConflictException("Нельзя включить направление с прошедшим сроком. Продлите или уберите дату «актуально до».");

        var before = Clone(direction);
        direction.ResortId = request.ResortId;
        direction.DepartureFrom = departureFrom;
        direction.DepartureTo = departureTo;
        direction.ValidUntil = request.ValidUntil;
        direction.Note = NormalizeNote(request.Note);
        direction.Enabled = enabled;

        Touch(direction);
        AddLog(direction.Id, "updated", before, direction);
        await SaveOrConflictAsync(cancellationToken);
        return await MapOneAsync(direction.Id, cancellationToken);
    }

    public async Task<ShowcaseDirectionDto> SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken)
    {
        var direction = await db.ShowcaseDirections.FirstOrDefaultAsync(d => d.Id == id, cancellationToken)
            ?? throw new NotFoundException("Направление не найдено.");
        var today = await TodayAsync(direction.SourceId, cancellationToken);
        if (enabled && ShowcaseDirectionRules.IsExpired(direction.ValidUntil, today))
            throw new ConflictException("Нельзя включить направление с прошедшим сроком. Продлите или уберите дату «актуально до».");

        if (direction.Enabled == enabled)
            return await MapOneAsync(direction.Id, cancellationToken);

        var before = Clone(direction);
        direction.Enabled = enabled;
        Touch(direction);
        AddLog(direction.Id, enabled ? "enabled" : "disabled", before, direction);
        await db.SaveChangesAsync(cancellationToken);
        return await MapOneAsync(direction.Id, cancellationToken);
    }

    public async Task<ShowcaseDirectionListDto> ReorderAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var directions = await db.ShowcaseDirections.ToListAsync(cancellationToken);
        if (ids.Count != directions.Count
            || ids.Distinct().Count() != ids.Count
            || ids.Any(id => directions.All(d => d.Id != id)))
        {
            throw new AppValidationException("Нужен полный список направлений без пропусков, повторов и неизвестных идентификаторов.");
        }

        var before = directions.OrderBy(d => d.Position).Select(d => d.Id).ToArray();
        var now = clock.GetUtcNow();
        for (var i = 0; i < ids.Count; i++)
        {
            var direction = directions.Single(d => d.Id == ids[i]);
            direction.Position = i + 1;
            direction.UpdatedAt = now;
            direction.UpdatedBy = ActorId();
        }

        db.ShowcaseDirectionLogs.Add(new ShowcaseDirectionLog
        {
            Id = Guid.NewGuid(),
            DirectionId = ids.Count == 0 ? null : ids[0],
            At = now,
            ActorId = ActorId(),
            ActorRole = ActorRole(),
            Action = "reordered",
            Details = JsonSerializer.Serialize(new { before, after = ids }, Json)
        });
        await db.SaveChangesAsync(cancellationToken);
        return await ListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ShowcaseSuggestionDto>> ListSuggestionsAsync(string? state, CancellationToken cancellationToken)
    {
        var query = db.ShowcaseDirectionSuggestions.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(state))
            query = query.Where(s => s.State == state);
        var rows = await query.OrderByDescending(s => s.CreatedAt).ThenBy(s => s.Id).ToListAsync(cancellationToken);
        return rows.Select(MapSuggestion).ToList();
    }

    public async Task<ShowcaseSuggestionDto> AcceptSuggestionAsync(Guid id, CancellationToken cancellationToken)
        => await DecideAsync(id, accept: true, cancellationToken);

    public async Task<ShowcaseSuggestionDto> RejectSuggestionAsync(Guid id, CancellationToken cancellationToken)
        => await DecideAsync(id, accept: false, cancellationToken);

    public async Task<ShowcaseLogPageDto> ListLogAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.ShowcaseDirectionLogs.AsNoTracking();
        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(r => r.At)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        return new ShowcaseLogPageDto(
            rows.Select(r => new ShowcaseLogItemDto(r.Id, r.DirectionId, r.At, r.ActorId, r.ActorRole, r.Action, r.Details)).ToList(),
            total,
            page,
            pageSize);
    }

    private async Task<ShowcaseSuggestionDto> DecideAsync(Guid id, bool accept, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM showcase_direction_suggestions WHERE id = {id} FOR UPDATE",
            cancellationToken);

        var suggestion = await db.ShowcaseDirectionSuggestions.FirstOrDefaultAsync(s => s.Id == id, cancellationToken)
            ?? throw new NotFoundException("Предложение не найдено.");
        if (!string.Equals(suggestion.State, "new", StringComparison.Ordinal))
            throw new ConflictException("Предложение уже рассмотрено.");

        Guid? directionId = suggestion.DirectionId;
        if (accept)
        {
            if (string.Equals(suggestion.Kind, "add", StringComparison.Ordinal))
            {
                var created = await CreateWithoutSaveAsync(new CreateDirectionRequest(
                    suggestion.SourceId,
                    suggestion.CountryId,
                    suggestion.DepartureCityId,
                    suggestion.ResortId,
                    suggestion.DepartureFrom,
                    suggestion.DepartureTo,
                    null,
                    null,
                    true), ShowcaseDirectionRules.OriginSuggested, cancellationToken);
                directionId = created.Id;
                AddLog(created.Id, "suggestion_accepted", null, created, suggestion.Id);
            }
            else if (string.Equals(suggestion.Kind, "disable", StringComparison.Ordinal))
            {
                if (suggestion.DirectionId is not { } targetId)
                    throw new AppValidationException("Для отключения нужно направление.");
                var direction = await db.ShowcaseDirections.FirstOrDefaultAsync(d => d.Id == targetId, cancellationToken)
                    ?? throw new NotFoundException("Направление не найдено.");
                var before = Clone(direction);
                direction.Enabled = false;
                Touch(direction);
                AddLog(direction.Id, "suggestion_accepted", before, direction, suggestion.Id);
            }
            else
            {
                throw new AppValidationException("Неизвестный вид предложения.");
            }
        }
        else
        {
            db.ShowcaseDirectionLogs.Add(new ShowcaseDirectionLog
            {
                Id = Guid.NewGuid(),
                DirectionId = suggestion.Kind == "disable" ? suggestion.DirectionId : null,
                At = clock.GetUtcNow(),
                ActorId = ActorId(),
                ActorRole = ActorRole(),
                Action = "suggestion_rejected",
                Details = JsonSerializer.Serialize(new { suggestionId = suggestion.Id, before = suggestion.State, after = "rejected" }, Json)
            });
        }

        suggestion.State = accept ? "accepted" : "rejected";
        suggestion.DecidedBy = ActorId();
        suggestion.DecidedAt = clock.GetUtcNow();
        suggestion.DirectionId = directionId ?? suggestion.DirectionId;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(cancellationToken);
            throw new ConflictException("Такое направление уже есть.");
        }

        return MapSuggestion(suggestion);
    }

    private async Task<ShowcaseDirection> CreateWithoutSaveAsync(
        CreateDirectionRequest request, string origin, CancellationToken cancellationToken)
    {
        await ValidateDictionariesAsync(request.SourceId, request.CountryId, request.DepartureCityId, request.ResortId, cancellationToken);
        var today = await TodayAsync(request.SourceId, cancellationToken);
        var range = ShowcaseDirectionRules.ResolveDepartureRange(request.DepartureFrom, request.DepartureTo, today);
        ThrowIfInvalid(range.From, range.To, request.Note);
        var now = clock.GetUtcNow();
        var position = (await db.ShowcaseDirections.Select(d => (int?)d.Position).MaxAsync(cancellationToken) ?? 0) + 1;
        var direction = new ShowcaseDirection
        {
            Id = Guid.NewGuid(),
            SourceId = request.SourceId,
            CountryId = request.CountryId,
            DepartureCityId = request.DepartureCityId,
            ResortId = request.ResortId,
            DepartureFrom = range.From,
            DepartureTo = range.To,
            Enabled = request.Enabled ?? true,
            ValidUntil = request.ValidUntil,
            Position = position,
            Origin = origin,
            Note = NormalizeNote(request.Note),
            CreatedBy = ActorId(),
            CreatedAt = now,
            UpdatedBy = ActorId(),
            UpdatedAt = now
        };
        db.ShowcaseDirections.Add(direction);
        return direction;
    }

    private async Task ValidateDictionariesAsync(
        Guid? sourceId, Guid countryId, Guid departureCityId, Guid? resortId, CancellationToken cancellationToken)
    {
        if (countryId == Guid.Empty || departureCityId == Guid.Empty)
            throw new AppValidationException("Нужны идентификаторы страны и города вылета.");
        if (sourceId is { } sid && !await db.Sources.AnyAsync(s => s.Id == sid, cancellationToken))
            throw new AppValidationException("Источник не найден в справочнике.");
        if (!await db.Countries.AnyAsync(c => c.Id == countryId, cancellationToken))
            throw new AppValidationException("Страна не найдена в справочнике.");
        if (!await db.DepartureCities.AnyAsync(c => c.Id == departureCityId, cancellationToken))
            throw new AppValidationException("Город вылета не найден в справочнике.");
        if (resortId is { } rid)
        {
            var resort = await db.Resorts.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rid, cancellationToken)
                ?? throw new AppValidationException("Курорт не найден в справочнике.");
            if (resort.CountryId != countryId)
                throw new AppValidationException("Курорт не принадлежит выбранной стране.");
        }
    }

    private static void ThrowIfInvalid(DateOnly from, DateOnly to, string? note)
    {
        if (ShowcaseDirectionRules.ValidateRange(from, to) is { } rangeError)
            throw new AppValidationException(rangeError);
        if (ShowcaseDirectionRules.ValidateNote(note) is { } noteError)
            throw new AppValidationException(noteError);
    }

    private async Task SaveOrConflictAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            throw new ConflictException("Такое направление уже есть.");
        }
    }

    private static bool IsUniqueViolation(DbUpdateException exception)
        => exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
           || exception.InnerException?.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private async Task<DateOnly> TodayAsync(Guid? sourceId, CancellationToken cancellationToken)
    {
        var zone = ShowcaseDirectionRules.DefaultTimeZone;
        if (sourceId is { } id)
        {
            var source = await db.Sources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
            if (source is not null)
                zone = source.BudgetTimezone;
        }

        return BudgetCalendar.LocalDay(clock, zone);
    }

    private void Touch(ShowcaseDirection direction)
    {
        direction.UpdatedAt = clock.GetUtcNow();
        direction.UpdatedBy = ActorId();
    }

    private Guid? ActorId() => currentUser.IsAuthenticated ? currentUser.UserId : null;

    private string ActorRole() => string.IsNullOrWhiteSpace(currentUser.Role) ? "system" : currentUser.Role;

    private void AddLog(Guid? directionId, string action, ShowcaseDirection? before, ShowcaseDirection after, Guid? suggestionId = null)
    {
        db.ShowcaseDirectionLogs.Add(new ShowcaseDirectionLog
        {
            Id = Guid.NewGuid(),
            DirectionId = directionId,
            At = clock.GetUtcNow(),
            ActorId = ActorId(),
            ActorRole = ActorRole(),
            Action = action,
            Details = JsonSerializer.Serialize(new
            {
                suggestionId,
                before = before is null ? null : Snapshot(before),
                after = Snapshot(after)
            }, Json)
        });
    }

    private static ShowcaseDirection Clone(ShowcaseDirection direction) => new()
    {
        Id = direction.Id,
        SourceId = direction.SourceId,
        CountryId = direction.CountryId,
        DepartureCityId = direction.DepartureCityId,
        ResortId = direction.ResortId,
        DepartureFrom = direction.DepartureFrom,
        DepartureTo = direction.DepartureTo,
        Enabled = direction.Enabled,
        ValidUntil = direction.ValidUntil,
        Position = direction.Position,
        Origin = direction.Origin,
        Note = direction.Note
    };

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

    private static string? NormalizeNote(string? note)
        => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private async Task<ShowcaseDirectionDto> MapOneAsync(Guid id, CancellationToken cancellationToken)
    {
        var direction = await db.ShowcaseDirections.AsNoTracking().SingleAsync(d => d.Id == id, cancellationToken);
        var sources = await db.Sources.AsNoTracking().ToListAsync(cancellationToken);
        return (await MapManyAsync([direction], sources, cancellationToken))[0];
    }

    private async Task<IReadOnlyList<ShowcaseDirectionDto>> MapManyAsync(
        IReadOnlyList<ShowcaseDirection> directions,
        IReadOnlyList<Source> sources,
        CancellationToken cancellationToken)
    {
        if (directions.Count == 0)
            return [];

        var ids = directions.Select(d => d.Id).ToArray();
        var countryIds = directions.Select(d => d.CountryId).Distinct().ToArray();
        var cityIds = directions.Select(d => d.DepartureCityId).Distinct().ToArray();
        var now = clock.GetUtcNow();
        var days = await db.ShowcaseDirectionDays.AsNoTracking()
            .Where(d => ids.Contains(d.DirectionId))
            .ToListAsync(cancellationToken);
        var hotels = await db.Hotels.AsNoTracking()
            .Where(h => countryIds.Contains(h.CountryId))
            .ToListAsync(cancellationToken);
        var snapshots = await db.PriceFromSnapshots.AsNoTracking()
            .Where(s => s.ExpiresAt > now && cityIds.Contains(s.DepartureCityId))
            .ToListAsync(cancellationToken);
        var sourceMap = sources.ToDictionary(s => s.Id);

        return directions.Select(direction =>
        {
            var today = TodayOf(direction, sourceMap);
            var expired = ShowcaseDirectionRules.IsExpired(direction.ValidUntil, today);
            var dayRows = days.Where(d => d.DirectionId == direction.Id && IsCurrentSourceDay(d, sourceMap)).ToList();
            var used = dayRows.Sum(d => d.RequestsUsed);
            var waiting = dayRows.Any(d => d.Waiting);
            var limit = BackgroundLimit(direction, sources);
            var share = limit <= 0 ? 0 : Math.Round((decimal)used / limit, 4);
            var matchingHotels = hotels.Where(h => h.CountryId == direction.CountryId
                                                  && (direction.ResortId == null || h.ResortId == direction.ResortId))
                .Select(h => h.Id)
                .ToHashSet();
            var live = snapshots.Where(s => matchingHotels.Contains(s.HotelId)
                                            && s.DepartureCityId == direction.DepartureCityId
                                            && WeekOverlaps(s.WeekStart, direction.DepartureFrom, direction.DepartureTo))
                .ToList();
            var hotelsWithPrice = live.Select(s => s.HotelId).Distinct().Count();
            DateTimeOffset? lastUpdated = live.Count == 0 ? direction.UpdatedAt : live.Max(s => s.ReceivedAt);
            var (state, label) = ShowcaseDirectionRules.Describe(direction.Enabled, expired, waiting);
            return new ShowcaseDirectionDto(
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
                direction.Note,
                state,
                label,
                lastUpdated,
                hotelsWithPrice,
                used,
                share,
                waiting);
        }).ToList();
    }

    private async Task<IReadOnlyList<ShowcaseBudgetDto>> BudgetsAsync(
        IReadOnlyList<Source> sources, CancellationToken cancellationToken)
    {
        var result = new List<ShowcaseBudgetDto>();
        var sourceIds = sources.Select(s => s.Id).ToArray();
        var days = await db.SourceBudgetDays.AsNoTracking()
            .Where(d => sourceIds.Contains(d.SourceId) && d.Share == BudgetShareNames.Background)
            .ToListAsync(cancellationToken);
        foreach (var source in sources.OrderBy(s => s.Priority).ThenBy(s => s.Code))
        {
            var today = BudgetCalendar.LocalDay(clock, source.BudgetTimezone);
            var shares = BudgetSharesParser.Parse(source.BudgetShares);
            var limit = shares.LimitOf(BudgetShareNames.Background, source.DailyBudget);
            var used = days.Where(d => d.SourceId == source.Id && d.Day == today && d.Share == BudgetShareNames.Background)
                .Select(d => d.Used)
                .FirstOrDefault();
            result.Add(new ShowcaseBudgetDto(source.Id, source.DailyBudget, limit, used, Math.Max(0, limit - used)));
        }

        return result;
    }

    private DateOnly TodayOf(ShowcaseDirection direction, IReadOnlyDictionary<Guid, Source> sources)
    {
        var zone = ShowcaseDirectionRules.DefaultTimeZone;
        if (direction.SourceId is { } id && sources.TryGetValue(id, out var source))
            zone = source.BudgetTimezone;
        return BudgetCalendar.LocalDay(clock, zone);
    }

    private bool IsCurrentSourceDay(ShowcaseDirectionDay day, IReadOnlyDictionary<Guid, Source> sources)
    {
        var zone = sources.TryGetValue(day.SourceId, out var source)
            ? source.BudgetTimezone
            : ShowcaseDirectionRules.DefaultTimeZone;
        return day.Day == BudgetCalendar.LocalDay(clock, zone);
    }

    private static int BackgroundLimit(ShowcaseDirection direction, IReadOnlyList<Source> sources)
    {
        if (direction.SourceId is { } id)
        {
            var source = sources.FirstOrDefault(s => s.Id == id);
            if (source is null)
                return 0;
            return BudgetSharesParser.Parse(source.BudgetShares).LimitOf(BudgetShareNames.Background, source.DailyBudget);
        }

        return sources.Where(s => s.Enabled)
            .Sum(s => BudgetSharesParser.Parse(s.BudgetShares).LimitOf(BudgetShareNames.Background, s.DailyBudget));
    }

    private static bool WeekOverlaps(DateOnly weekStart, DateOnly from, DateOnly to)
        => weekStart <= to && weekStart.AddDays(6) >= from;

    private static ShowcaseSuggestionDto MapSuggestion(ShowcaseDirectionSuggestion row) => new(
        row.Id, row.Kind, row.DirectionId, row.SourceId, row.CountryId, row.DepartureCityId, row.ResortId,
        row.DepartureFrom, row.DepartureTo, row.Reason, row.EstimatedRequestsPerDay, row.State, row.Provider, row.CreatedAt);
}
