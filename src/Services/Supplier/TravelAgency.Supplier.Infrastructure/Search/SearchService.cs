using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Application.PriceFrom;
using TravelAgency.Supplier.Application.Search;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.PriceFrom;
using TravelAgency.Supplier.Domain.Search;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.Search;

public sealed class SearchService : ISearchService
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IServiceScopeFactory _scopes;
    private readonly ISourceHost _host;
    private readonly ISourceRegistry _registry;
    private readonly IPriceFromWriter _priceFrom;
    private readonly HotSessionCache _cache;
    private readonly SearchWorkQueue _queue;
    private readonly ActualizeRateLimiter _actualizeLimiter;
    private readonly SupplierMetrics _metrics;
    private readonly TimeProvider _clock;
    private readonly SearchOptions _options;
    private readonly SourceHostOptions _hostOptions;
    private readonly ILogger<SearchService> _logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _queryLocks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, byte> _active = new();
    private readonly ConcurrentDictionary<Guid, byte> _executing = new();

    public SearchService(
        IServiceScopeFactory scopes,
        ISourceHost host,
        ISourceRegistry registry,
        IPriceFromWriter priceFrom,
        HotSessionCache cache,
        SearchWorkQueue queue,
        ActualizeRateLimiter actualizeLimiter,
        SupplierMetrics metrics,
        TimeProvider clock,
        IOptions<SearchOptions> options,
        IOptions<SourceHostOptions> hostOptions,
        ILogger<SearchService> logger)
    {
        _scopes = scopes;
        _host = host;
        _registry = registry;
        _priceFrom = priceFrom;
        _cache = cache;
        _queue = queue;
        _actualizeLimiter = actualizeLimiter;
        _metrics = metrics;
        _clock = clock;
        _options = options.Value;
        _hostOptions = hostOptions.Value;
        _logger = logger;
    }

    public async Task<SearchStartedDto> StartAsync(SearchQueryRequest query, CancellationToken cancellationToken)
    {
        var normalized = await ValidateAndNormalizeAsync(query, cancellationToken);
        var queryKey = OfferMerge.QueryKey(normalized.Canonical);
        var gate = _queryLocks.GetOrAdd(queryKey, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            var live = await FindLiveAsync(queryKey, cancellationToken);
            if (live is not null)
            {
                EnsureExecutor(live);
                _metrics.RecordSearchSharedHit();
                return new SearchStartedDto(live.Id, Created: false);
            }

            var now = _clock.GetUtcNow();
            var session = new SearchSession
            {
                Id = Guid.NewGuid(),
                QueryKey = queryKey,
                Query = normalized.Canonical,
                Status = "running",
                Progress = 0,
                SourceStates = "{}",
                CreatedAt = now,
                ExpiresAt = now.AddMinutes(_options.SessionMinutes)
            };

            await using (var scope = _scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
                db.SearchSessions.Add(session);
                await db.SaveChangesAsync(cancellationToken);
            }

            _cache.Put(session);
            _metrics.RecordSearchSessions(1);
            EnsureExecutor(session);
            return new SearchStartedDto(session.Id, Created: true);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task RecoverRunningAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var now = _clock.GetUtcNow();
        var running = await db.SearchSessions.AsNoTracking()
            .Where(s => s.Status == "running" && s.ExpiresAt > now)
            .ToListAsync(cancellationToken);
        foreach (var session in running)
        {
            _cache.Put(session);
            EnsureExecutor(session);
        }
    }

    public async Task RunSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        if (!_executing.TryAdd(sessionId, 0))
            return;

        try
        {
            SearchSession? session;
            NormalizedQuery normalized;
            await using (var scope = _scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
                session = await db.SearchSessions.FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
                if (session is null)
                    return;
                if (session.Status is "completed" or "failed")
                    return;
                normalized = NormalizedQuery.Parse(session.Query);
            }

            try
            {
                await ExecuteSearchAsync(session, normalized, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Поиск {SearchId} завершился с ошибкой.", sessionId);
                await CompleteAsync(sessionId, 100, "failed", cancellationToken);
            }
        }
        finally
        {
            _executing.TryRemove(sessionId, out _);
            _active.TryRemove(sessionId, out _);
        }
    }

    public async Task<SearchPageDto> GetPageAsync(Guid searchId, string? after, CancellationToken cancellationToken)
    {
        var session = await LoadLiveSessionAsync(searchId, cancellationToken);
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var offers = await db.SearchOffers.AsNoTracking()
            .Where(o => o.SessionId == searchId)
            .ToListAsync(cancellationToken);
        var priorities = await db.Sources.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Priority, cancellationToken);

        // Порядок получения не меняется, когда приходят новые, в том числе более дешёвые предложения.
        var readAt = _clock.GetUtcNow();
        var folded = FoldClient(SelectVisibleAt(offers, priorities, readAt));
        var pageSize = Math.Max(1, _options.PageSize);
        IEnumerable<SearchOffer> remaining = folded;
        (long Seq, Guid OfferId)? position = null;
        if (!string.IsNullOrWhiteSpace(after))
        {
            var (seq, afterId) = ParseCursor(after, offers);
            position = (seq, afterId);
            if (CursorTime(after) is { } then
                && ExpiredVisibilityChanged(offers, priorities, then, folded, seq, afterId).Count > 0)
            {
                await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
                var locked = await db.SearchSessions
                    .FromSqlInterpolated($"SELECT * FROM search_sessions WHERE id = {searchId} FOR UPDATE")
                    .FirstOrDefaultAsync(cancellationToken);
                if (locked is not null)
                {
                    var tracked = await db.SearchOffers.Where(o => o.SessionId == searchId).ToListAsync(cancellationToken);
                    var current = FoldClient(SelectVisibleAt(tracked, priorities, readAt));
                    foreach (var visible in ExpiredVisibilityChanged(tracked, priorities, then, current, seq, afterId))
                    {
                        locked.NextOfferSeq++;
                        visible.ArrivalSeq = locked.NextOfferSeq;
                    }
                    await db.SaveChangesAsync(cancellationToken);
                    await tx.CommitAsync(cancellationToken);
                    folded = FoldClient(SelectVisibleAt(tracked, priorities, readAt));
                }
            }

            remaining = folded.Where(o =>
                o.ArrivalSeq > seq
                || (o.ArrivalSeq == seq && o.OfferId.CompareTo(afterId) > 0));
        }

        var slice = remaining.Take(pageSize).ToList();
        var cursor = slice.Count > 0
            ? FormatCursor(slice[^1].ArrivalSeq, slice[^1].OfferId, readAt)
            : position is { } previousPosition
                ? FormatCursor(previousPosition.Seq, previousPosition.OfferId, readAt)
                : after;
        var completed = session.Status is "completed" or "failed";
        var page = slice.Select(o => JsonSerializer.Deserialize<OfferPublicDto>(o.PublicJson, Json)!).ToList();
        return new SearchPageDto(session.Progress, completed, page, cursor);
    }

    public async Task<OfferStaffDto> GetStaffOfferAsync(Guid offerId, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var offer = await db.SearchOffers.AsNoTracking().FirstOrDefaultAsync(o => o.OfferId == offerId, cancellationToken)
            ?? throw new NotFoundException("Предложение не найдено.");
        await LoadLiveSessionAsync(offer.SessionId, cancellationToken);

        var variants = await db.SearchOffers.AsNoTracking()
            .Where(o => o.SessionId == offer.SessionId && o.FoldKey == offer.FoldKey)
            .OrderBy(o => o.PriceRub)
            .ThenBy(o => o.OfferId)
            .ToListAsync(cancellationToken);

        var staff = JsonSerializer.Deserialize<OfferStaffDto>(offer.StaffJson, Json)
            ?? throw new NotFoundException("Предложение не найдено.");
        var variantDtos = variants.Select(v =>
        {
            var item = JsonSerializer.Deserialize<OfferStaffDto>(v.StaffJson, Json)!;
            return new StaffVariantDto(v.OfferId, v.PriceRub, item.Source, item.Operator, item.SourceOfferRef, item.SourceTourUrl);
        }).ToList();

        return staff with { Variants = variantDtos };
    }

    public async Task<ActualizeDto> ActualizeAsync(Guid offerId, Guid userId, CancellationToken cancellationToken)
    {
        if (!_actualizeLimiter.TryAcquire(userId, Math.Max(1, _options.ActualizePerMinute)))
            throw new SourceBudgetExceededException("Слишком много запросов актуализации. Подождите минуту.");

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var offer = await db.SearchOffers.FirstOrDefaultAsync(o => o.OfferId == offerId, cancellationToken)
            ?? throw new NotFoundException("Предложение не найдено.");
        await LoadLiveSessionAsync(offer.SessionId, cancellationToken);

        var now = _clock.GetUtcNow();
        if (offer.ActualizedUntil is { } until && until > now && !string.IsNullOrWhiteSpace(offer.ActualizedJson))
        {
            _metrics.RecordActualize("cached");
            return JsonSerializer.Deserialize<ActualizeDto>(offer.ActualizedJson, Json)!;
        }

        var staff = JsonSerializer.Deserialize<OfferStaffDto>(offer.StaffJson, Json)
            ?? throw new NotFoundException("Предложение не найдено.");

        ActualizeResult result;
        try
        {
            result = await _host.ExecuteAsync(
                offer.SourceId,
                BudgetShareKind.Actualization,
                "Actualize",
                SourceCapabilities.Actualize,
                (adapter, ct) => adapter.ActualizeAsync(new SourceOfferRef(staff.SourceOfferRef), ct),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _metrics.RecordActualize("failed");
            throw;
        }

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockSessionAsync(db, offer.SessionId, cancellationToken);
        await db.Entry(offer).ReloadAsync(cancellationToken);
        if (db.Entry(offer).State == EntityState.Detached)
            throw new NotFoundException("Предложение не найдено.");
        var visibility = await CaptureVisibilityAsync(db, offer.SessionId, cancellationToken);

        var dto = new ActualizeDto(
            result.Status.ToString(),
            result.TotalPrice ?? result.Offer?.PriceRub ?? result.Offer?.Price ?? offer.PriceRub,
            result.Flights.Select(f => new FlightDto(
                f.Direction, f.Carrier, f.FlightNumber, f.FromAirport, f.ToAirport, f.DepartsAtLocal, f.ArrivesAtLocal)).ToList(),
            result.Surcharges.Select(s => new SurchargeDto(s.Name, s.Amount, s.Currency)).ToList(),
            AvailabilityText(result.Offer?.Hotel ?? Availability.Unknown),
            FlightAvailabilityText(result.Offer));

        offer.ActualizedJson = JsonSerializer.Serialize(dto, Json);
        offer.ActualizedUntil = now.AddMinutes(_options.ActualizeCacheMinutes);
        if (result.Offer is not null)
        {
            offer.PriceRub = result.Offer.PriceRub ?? result.Offer.Price;
            var publicOffer = JsonSerializer.Deserialize<OfferPublicDto>(offer.PublicJson, Json)
                ?? throw new NotFoundException("Предложение не найдено.");
            offer.PublicJson = JsonSerializer.Serialize(
                publicOffer with { PriceRub = offer.PriceRub, Availability = dto.Availability }, Json);
            offer.StaffJson = JsonSerializer.Serialize(
                staff with { PriceRub = offer.PriceRub, Availability = dto.Availability }, Json);
        }

        await MoveNewlyVisibleAsync(db, offer.SessionId, visibility, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        _metrics.RecordActualize(result.Status.ToString());
        return dto;
    }

    private static async Task LockSessionAsync(SupplierDbContext db, Guid sessionId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM search_sessions WHERE id = {sessionId} FOR UPDATE",
            cancellationToken);
    }

    public async Task<OfferSnapshotLookup> GetOfferSnapshotAsync(
        Guid offerId,
        bool actualize,
        int adults,
        IReadOnlyList<int> childAges,
        CancellationToken cancellationToken,
        Guid? userId = null)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var offer = await db.SearchOffers.FirstOrDefaultAsync(o => o.OfferId == offerId, cancellationToken);
        if (offer is null)
            return new OfferSnapshotLookup(OfferSnapshotLookupStatus.NotFound, null);

        var session = await db.SearchSessions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == offer.SessionId, cancellationToken);
        if (session is null)
            return new OfferSnapshotLookup(OfferSnapshotLookupStatus.NotFound, null);
        if (session.ExpiresAt <= _clock.GetUtcNow())
            return new OfferSnapshotLookup(OfferSnapshotLookupStatus.Expired, null);

        if (adults != 0 || childAges.Count > 0)
        {
            var search = NormalizedQuery.Parse(session.Query);
            if (adults != search.Adults || !childAges.OrderBy(a => a).SequenceEqual((search.ChildAges ?? []).OrderBy(a => a)))
                throw new AppValidationException("Состав туристов не совпадает с составом предложения. Повторите поиск.");
        }

        ActualizeDto? actualized = null;
        var confirmed = false;
        var notAvailable = false;
        DateTimeOffset? actualizedAt = null;
        if (actualize)
        {
            try
            {
                actualized = await ActualizeForSnapshotAsync(db, offer, userId, cancellationToken);
                actualizedAt = offer.ActualizedUntil?.AddMinutes(-_options.ActualizeCacheMinutes) ?? _clock.GetUtcNow();
                if (string.Equals(actualized.Status, nameof(ActualizeStatus.NotAvailable), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(actualized.Availability, "none", StringComparison.OrdinalIgnoreCase)
                    || (string.Equals(actualized.FlightAvailability, "none", StringComparison.OrdinalIgnoreCase)
                        && JsonSerializer.Deserialize<OfferPublicDto>(offer.PublicJson, Json)?.FlightIncluded == true))
                {
                    notAvailable = true;
                    confirmed = false;
                }
                else if (string.Equals(actualized.Status, nameof(ActualizeStatus.Failed), StringComparison.OrdinalIgnoreCase))
                {
                    confirmed = false;
                    actualized = null;
                    actualizedAt = null;
                }
                else
                {
                    confirmed = true;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _metrics.RecordActualize("failed");
                confirmed = false;
                actualized = null;
                actualizedAt = null;
                await db.Entry(offer).ReloadAsync(cancellationToken);
                if (db.Entry(offer).State == EntityState.Detached)
                    return new OfferSnapshotLookup(OfferSnapshotLookupStatus.NotFound, null);
            }
        }

        if (session.ExpiresAt <= _clock.GetUtcNow())
            return new OfferSnapshotLookup(OfferSnapshotLookupStatus.Expired, null);

        var snapshot = await BuildSnapshotAsync(
            db, offer, session, adults, childAges, actualized, confirmed, actualizedAt, cancellationToken);
        return new OfferSnapshotLookup(
            notAvailable ? OfferSnapshotLookupStatus.NotAvailable : OfferSnapshotLookupStatus.Ok,
            snapshot);
    }

    public async Task<IReadOnlyList<HotelSummaryLookup>> GetHotelSummariesAsync(
        IReadOnlyList<Guid> hotelIds,
        CancellationToken cancellationToken)
    {
        if (hotelIds.Count == 0)
            return [];

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var ids = hotelIds.Distinct().ToArray();
        var rows = await (
            from hotel in db.Hotels.AsNoTracking()
            join country in db.Countries.AsNoTracking() on hotel.CountryId equals country.Id
            join resort in db.Resorts.AsNoTracking() on hotel.ResortId equals resort.Id
            where ids.Contains(hotel.Id)
            select new HotelSummaryLookup(hotel.Id, hotel.Name, country.Name, resort.Name, hotel.Stars ?? 0)
        ).ToListAsync(cancellationToken);
        return rows;
    }

    private async Task<ActualizeDto> ActualizeForSnapshotAsync(
        SupplierDbContext db,
        SearchOffer offer,
        Guid? userId,
        CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        if (offer.ActualizedUntil is { } until && until > now && !string.IsNullOrWhiteSpace(offer.ActualizedJson))
        {
            _metrics.RecordActualize("cached");
            return JsonSerializer.Deserialize<ActualizeDto>(offer.ActualizedJson, Json)!;
        }

        if (userId is Guid user && !_actualizeLimiter.TryAcquire(user, Math.Max(1, _options.ActualizePerMinute)))
            throw new SourceBudgetExceededException("Слишком много запросов актуализации. Подождите минуту.");

        var staff = JsonSerializer.Deserialize<OfferStaffDto>(offer.StaffJson, Json)
            ?? throw new NotFoundException("Предложение не найдено.");

        var result = await _host.ExecuteAsync(
            offer.SourceId,
            BudgetShareKind.Actualization,
            "Actualize",
            SourceCapabilities.Actualize,
            (adapter, ct) => adapter.ActualizeAsync(new SourceOfferRef(staff.SourceOfferRef), ct),
            cancellationToken);

        var dto = new ActualizeDto(
            result.Status.ToString(),
            result.TotalPrice ?? result.Offer?.PriceRub ?? result.Offer?.Price ?? offer.PriceRub,
            result.Flights.Select(f => new FlightDto(
                f.Direction, f.Carrier, f.FlightNumber, f.FromAirport, f.ToAirport, f.DepartsAtLocal, f.ArrivesAtLocal)).ToList(),
            result.Surcharges.Select(s => new SurchargeDto(s.Name, s.Amount, s.Currency)).ToList(),
            AvailabilityText(result.Offer?.Hotel ?? Availability.Unknown),
            FlightAvailabilityText(result.Offer));

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockSessionAsync(db, offer.SessionId, cancellationToken);
        await db.Entry(offer).ReloadAsync(cancellationToken);
        if (db.Entry(offer).State == EntityState.Detached)
            throw new NotFoundException("Предложение не найдено.");
        var visibility = await CaptureVisibilityAsync(db, offer.SessionId, cancellationToken);

        var previousPrice = offer.PriceRub;
        var previousPublic = offer.PublicJson;
        var previousStaff = offer.StaffJson;
        var previousActualizedJson = offer.ActualizedJson;
        var previousUntil = offer.ActualizedUntil;
        offer.ActualizedJson = JsonSerializer.Serialize(dto, Json);
        offer.ActualizedUntil = now.AddMinutes(_options.ActualizeCacheMinutes);
        if (result.Offer is not null)
        {
            offer.PriceRub = result.Offer.PriceRub ?? result.Offer.Price;
            var publicOffer = JsonSerializer.Deserialize<OfferPublicDto>(offer.PublicJson, Json)
                ?? throw new NotFoundException("Предложение не найдено.");
            offer.PublicJson = JsonSerializer.Serialize(
                publicOffer with { PriceRub = offer.PriceRub, Availability = dto.Availability }, Json);
            offer.StaffJson = JsonSerializer.Serialize(
                staff with { PriceRub = offer.PriceRub, Availability = dto.Availability }, Json);
        }

        try
        {
            await MoveNewlyVisibleAsync(db, offer.SessionId, visibility, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        catch
        {
            offer.PriceRub = previousPrice;
            offer.PublicJson = previousPublic;
            offer.StaffJson = previousStaff;
            offer.ActualizedJson = previousActualizedJson;
            offer.ActualizedUntil = previousUntil;
            db.Entry(offer).State = EntityState.Unchanged;
            throw;
        }

        _metrics.RecordActualize(result.Status.ToString());
        return dto;
    }

    private async Task<OfferSnapshotData> BuildSnapshotAsync(
        SupplierDbContext db,
        SearchOffer offer,
        SearchSession session,
        int adults,
        IReadOnlyList<int> childAges,
        ActualizeDto? actualized,
        bool confirmed,
        DateTimeOffset? actualizedAt,
        CancellationToken cancellationToken)
    {
        var query = NormalizedQuery.Parse(session.Query);
        var publicOffer = JsonSerializer.Deserialize<OfferPublicDto>(offer.PublicJson, Json)
            ?? throw new NotFoundException("Предложение не найдено.");
        var staff = JsonSerializer.Deserialize<OfferStaffDto>(offer.StaffJson, Json)
            ?? throw new NotFoundException("Предложение не найдено.");
        var hotel = await db.Hotels.AsNoTracking().FirstAsync(h => h.Id == offer.HotelId, cancellationToken);
        var country = await db.Countries.AsNoTracking().FirstAsync(c => c.Id == hotel.CountryId, cancellationToken);
        var resort = await db.Resorts.AsNoTracking().FirstAsync(r => r.Id == hotel.ResortId, cancellationToken);
        var city = await db.DepartureCities.AsNoTracking().FirstAsync(c => c.Id == query.DepartureCityId, cancellationToken);
        var meals = await db.MealTypes.AsNoTracking().ToListAsync(cancellationToken);

        var meal = ResolveMeal(meals, publicOffer.Meal);
        var price = actualized?.PriceRub ?? offer.PriceRub;
        var hotelAvailability = actualized?.Availability ?? publicOffer.Availability;
        var flightAvailability = string.IsNullOrWhiteSpace(actualized?.FlightAvailability)
            ? "unknown"
            : actualized.FlightAvailability;
        var flights = actualized?.Flights ?? [];
        var surcharges = (actualized?.Surcharges ?? [])
            .Select(s => new SurchargeDto(s.Name, s.Amount, "RUB"))
            .ToList();
        var partyAdults = query.Adults;
        var partyChildren = query.ChildAges ?? [];
        var departure = publicOffer.DepartureDate;
        var nights = publicOffer.Nights;

        return new OfferSnapshotData(
            1,
            offer.OfferId,
            new HotelSummaryLookup(hotel.Id, hotel.Name, country.Name, resort.Name, hotel.Stars ?? 0),
            city.Name,
            departure,
            departure.AddDays(nights),
            nights,
            partyAdults,
            partyChildren,
            publicOffer.RoomName,
            meal.Code,
            meal.Name,
            publicOffer.FlightIncluded,
            flights,
            Money(price),
            null,
            null,
            surcharges,
            hotelAvailability,
            flightAvailability,
            publicOffer.InstantConfirm,
            confirmed,
            offer.ReceivedAt,
            actualizedAt,
            staff.Source,
            staff.Operator,
            staff.SourceOfferRef,
            staff.SourceTourUrl);
    }

    private static MealType ResolveMeal(List<MealType> meals, string meal)
    {
        var match = meals.FirstOrDefault(m =>
            string.Equals(m.Code, meal, StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.Name, meal, StringComparison.OrdinalIgnoreCase));
        return match ?? meals.First(m => m.Code == MealCodes.Other);
    }

    private static string Money(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private async Task ExecuteSearchAsync(SearchSession session, NormalizedQuery query, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var sources = await db.Sources.AsNoTracking()
            .Where(s => s.Enabled)
            .OrderBy(s => s.Priority)
            .ToListAsync(cancellationToken);

        if (sources.Count == 0)
        {
            await CompleteAsync(session.Id, 100, "completed", cancellationToken);
            return;
        }

        var progresses = new ConcurrentDictionary<Guid, int>();
        foreach (var source in sources)
            progresses[source.Id] = 0;

        var started = _clock.GetUtcNow();
        var timeout = TimeSpan.FromSeconds(Math.Max(1, _hostOptions.SearchTimeoutSeconds));
        using var timeoutCts = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        var watchdog = WatchSearchTimeoutAsync(started, timeout, timeoutCts, cancellationToken);

        var tasks = sources.Select(source => RunSourceSearchAsync(
            session.Id, source, query, progresses, linked.Token, cancellationToken)).ToArray();
        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Общий тайм-аут поиска: сессия завершается с уже полученными предложениями.
        }
        finally
        {
            timeoutCts.Cancel();
            try
            {
                await watchdog;
            }
            catch (OperationCanceledException)
            {
            }
        }

        await CompleteAsync(session.Id, 100, "completed", CancellationToken.None);
    }

    private async Task WatchSearchTimeoutAsync(
        DateTimeOffset started,
        TimeSpan timeout,
        CancellationTokenSource timeoutCts,
        CancellationToken caller)
    {
        while (!timeoutCts.IsCancellationRequested && !caller.IsCancellationRequested)
        {
            if (_clock.GetUtcNow() - started >= timeout)
            {
                timeoutCts.Cancel();
                return;
            }

            await Task.Delay(50, caller);
        }
    }

    private async Task RunSourceSearchAsync(
        Guid sessionId,
        Source source,
        NormalizedQuery query,
        ConcurrentDictionary<Guid, int> progresses,
        CancellationToken searchToken,
        CancellationToken caller)
    {
        try
        {
            SourceSearchQuery? mappedQuery;
            await using (var scope = _scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
                mappedQuery = await MapQueryAsync(db, source.Id, query, searchToken);
            }

            if (mappedQuery is null)
            {
                progresses[source.Id] = 100;
                await PublishProgressAsync(sessionId, progresses, caller);
                return;
            }

            var adapter = _registry.FindAdapter(source.AdapterType);
            if (adapter is null)
            {
                progresses[source.Id] = 100;
                await PublishProgressAsync(sessionId, progresses, caller);
                return;
            }

            if (adapter.Capabilities.HasFlag(SourceCapabilities.OnlineSearch))
                await PollOnlineSearchAsync(sessionId, source, query, mappedQuery, progresses, searchToken, caller);
            else if (adapter.Capabilities.HasFlag(SourceCapabilities.PriceList))
                await ReadPriceListAsync(sessionId, source, query, mappedQuery, progresses, searchToken, caller);
            else
                progresses[source.Id] = 100;
        }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested)
        {
            progresses[source.Id] = 100;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Источник {Source} прервал поиск {SearchId}.", source.Code, sessionId);
            progresses[source.Id] = 100;
        }

        await PublishProgressAsync(sessionId, progresses, caller);
    }

    private async Task PollOnlineSearchAsync(
        Guid sessionId,
        Source source,
        NormalizedQuery query,
        SourceSearchQuery sourceQuery,
        ConcurrentDictionary<Guid, int> progresses,
        CancellationToken searchToken,
        CancellationToken caller)
    {
            var startAdapter = _registry.FindAdapter(source.AdapterType);
            var reservedStarts = startAdapter?.EstimateSearchStarts(sourceQuery) ?? 1;
            var handle = await _host.ExecuteAsync(
            source.Id,
            BudgetShareKind.Visitors,
            "StartSearch",
            SourceCapabilities.OnlineSearch,
            (adapter, ct) => adapter.StartSearchAsync(sourceQuery, ct),
            searchToken,
            reservedStarts);

        while (!searchToken.IsCancellationRequested)
        {
            var poll = await _host.ExecuteAsync(
                source.Id,
                BudgetShareKind.Visitors,
                "PollSearch",
                SourceCapabilities.OnlineSearch,
                (adapter, ct) => adapter.PollSearchAsync(handle, ct),
                searchToken);
            progresses[source.Id] = Math.Clamp(poll.ProgressPercent, 0, 100);
            var delta = await SelectChangedOffersAsync(sessionId, source, query, poll.Offers, searchToken);
            await StoreOffersAsync(sessionId, source, query, delta, searchToken);
            await PublishProgressAsync(sessionId, progresses, caller);
            if (poll.Completed)
            {
                progresses[source.Id] = 100;
                return;
            }

            var delay = Math.Max(0, _options.PollIntervalMs);
            if (delay > 0)
                await Task.Delay(delay, searchToken);
        }
    }

    private async Task ReadPriceListAsync(
        Guid sessionId,
        Source source,
        NormalizedQuery query,
        SourceSearchQuery sourceQuery,
        ConcurrentDictionary<Guid, int> progresses,
        CancellationToken searchToken,
        CancellationToken caller)
    {
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await _host.ExecuteAsync(
                source.Id,
                BudgetShareKind.Visitors,
                "GetPriceList",
                SourceCapabilities.PriceList,
                (adapter, ct) => adapter.GetPriceListAsync(
                    new PriceListScope(sourceQuery.DepartureCityCode, sourceQuery.CountryCode, query.DateFrom, query.DateTo),
                    cursor,
                    ct),
                searchToken);
            pages++;
            var filtered = FilterPriceList(page.Offers, sourceQuery, query);
            await StoreOffersAsync(sessionId, source, query, filtered, searchToken);
            progresses[source.Id] = Math.Min(99, pages * 10);
            await PublishProgressAsync(sessionId, progresses, caller);
            cursor = page.NextCursor;
        } while (!string.IsNullOrEmpty(cursor) && !searchToken.IsCancellationRequested);

        progresses[source.Id] = 100;
    }

    private static List<SourceOffer> FilterPriceList(
        IReadOnlyList<SourceOffer> offers, SourceSearchQuery sourceQuery, NormalizedQuery query)
    {
        return offers.Where(o =>
        {
            if (o.DepartureDate < query.DateFrom || o.DepartureDate > query.DateTo)
                return false;
            if (o.Nights < query.NightsFrom || o.Nights > query.NightsTo)
                return false;
            if (o.Adults != query.Adults)
                return false;
            if (!o.ChildAges.OrderBy(a => a).SequenceEqual(query.ChildAges.OrderBy(a => a)))
                return false;
            if (sourceQuery.HotelCodes.Count > 0 && !sourceQuery.HotelCodes.Contains(o.HotelCode))
                return false;
            if (o.DepartureCityCode != sourceQuery.DepartureCityCode)
                return false;
            if (sourceQuery.MealCodes.Count > 0
                && !sourceQuery.MealCodes.Contains(o.MealCode, StringComparer.OrdinalIgnoreCase))
                return false;
            return true;
        }).ToList();
    }

    private async Task PublishProgressAsync(
        Guid sessionId, ConcurrentDictionary<Guid, int> progresses, CancellationToken cancellationToken)
    {
        var progress = progresses.Count == 0 ? 100 : (int)Math.Round(progresses.Values.Average());
        await UpdateProgressAsync(sessionId, progress, cancellationToken);
    }

    private async Task<IReadOnlyList<SourceOffer>> SelectChangedOffersAsync(
        Guid sessionId,
        Source source,
        NormalizedQuery query,
        IReadOnlyList<SourceOffer> offers,
        CancellationToken cancellationToken)
    {
        if (offers.Count == 0)
            return offers;

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var existing = await db.SearchOffers.AsNoTracking()
            .Where(o => o.SessionId == sessionId && o.SourceId == source.Id)
            .ToListAsync(cancellationToken);
        if (existing.Count == 0)
            return offers;

        var known = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var row in existing)
        {
            var staff = JsonSerializer.Deserialize<OfferStaffDto>(row.StaffJson, Json);
            if (staff is null || string.IsNullOrWhiteSpace(staff.SourceOfferRef))
                continue;
            known[staff.SourceOfferRef] = row.PriceRub;
        }

        return offers.Where(offer =>
        {
            var price = offer.PriceRub ?? offer.Price;
            if (!known.TryGetValue(offer.SourceOfferRef, out var previous))
                return true;
            return price < previous;
        }).ToList();
    }

    private async Task StoreOffersAsync(
        Guid sessionId,
        Source source,
        NormalizedQuery query,
        IReadOnlyList<SourceOffer> offers,
        CancellationToken cancellationToken)
    {
        if (offers.Count == 0)
            return;

        if (PriceFromRules.IsTwoAdultsWithoutChildren(query.Adults, query.ChildAges))
        {
            var snapshotInputs = offers.Select(o => new PriceFromOfferInput(
                source.Id,
                query.DepartureCityId,
                o.HotelCode,
                o.OperatorCode,
                o.MealCode,
                o.SourceOfferRef,
                o.DepartureDate,
                o.Nights,
                o.Adults,
                o.ChildAges,
                o.Price,
                o.Currency,
                o.PriceRub)).ToList();
            await _priceFrom.UpsertOffersAsync(snapshotInputs, cancellationToken);
        }

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var session = await db.SearchSessions
            .FromSqlInterpolated($"SELECT * FROM search_sessions WHERE id = {sessionId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);
        if (session is null || session.Status is "completed" or "failed")
        {
            await tx.RollbackAsync(cancellationToken);
            return;
        }

        var hotelCodes = offers.Select(o => o.HotelCode).Distinct().ToArray();
        var hotelMaps = (await db.HotelMappings.AsNoTracking()
            .Where(m => m.SourceId == source.Id && m.HotelId != null && hotelCodes.Contains(m.SourceHotelCode))
            .ToListAsync(cancellationToken))
            .ToLookup(m => m.SourceHotelCode);
        var mappedHotelIds = hotelMaps.SelectMany(g => g).Select(m => m.HotelId!.Value).Distinct().ToArray();
        var hotels = await db.Hotels.AsNoTracking()
            .Where(h => mappedHotelIds.Contains(h.Id))
            .ToDictionaryAsync(h => h.Id, cancellationToken);
        var operatorMaps = await db.SourceDictionaryMaps.AsNoTracking()
            .Where(m => m.SourceId == source.Id && m.Kind == DictionaryMapKinds.Operator && m.TargetId != null)
            .ToListAsync(cancellationToken);
        var mealMaps = await db.SourceDictionaryMaps.AsNoTracking()
            .Where(m => m.SourceId == source.Id && m.Kind == DictionaryMapKinds.Meal && m.TargetId != null)
            .ToListAsync(cancellationToken);
        var operators = await db.Operators.AsNoTracking().ToDictionaryAsync(o => o.Id, cancellationToken);
        var mealTypes = await db.MealTypes.AsNoTracking().ToListAsync(cancellationToken);
        var meals = mealTypes.ToDictionary(m => m.Code, m => m.Name, StringComparer.OrdinalIgnoreCase);
        var mealById = mealTypes.ToDictionary(m => m.Id);
        var existing = await db.SearchOffers.Where(o => o.SessionId == sessionId).ToListAsync(cancellationToken);
        var priorities = await db.Sources.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Priority, cancellationToken);
        var previousOffers = existing.Select(o => o.OfferId).ToHashSet();
        var previousVisible = FoldClient(SelectVisible(existing, priorities)).ToDictionary(o => o.FoldKey, o => o.OfferId);
        var removed = new List<SearchOffer>();

        foreach (var incoming in offers)
        {
            var hotelMap = hotelMaps[incoming.HotelCode].FirstOrDefault();
            if (hotelMap?.HotelId is not { } hotelId || !hotels.TryGetValue(hotelId, out var hotel))
                continue;
            if (query.HotelIds.Count > 0 && !query.HotelIds.Contains(hotelId))
                continue;
            if (query.ResortIds.Count > 0 && !query.ResortIds.Contains(hotel.ResortId))
                continue;
            if (query.StarsFrom is { } stars && (hotel.Stars ?? 0) < stars)
                continue;

            var operatorMap = operatorMaps.FirstOrDefault(m => m.SourceCode == incoming.OperatorCode);
            if (operatorMap?.TargetId is not { } operatorId || !operators.TryGetValue(operatorId, out var op))
                continue;

            var mealCode = ResolveMealCode(incoming.MealCode, mealMaps, mealById);
            var mealName = meals.TryGetValue(mealCode, out var name) ? name : mealCode;
            var price = incoming.PriceRub ?? incoming.Price;
            var mergeKey = OfferMerge.MergeKey(
                hotelId, operatorId, query.DepartureCityId, incoming.DepartureDate, incoming.Nights,
                incoming.RoomTypeCode, incoming.RoomName, mealCode, incoming.Adults, incoming.ChildAges, incoming.FlightIncluded);
            var foldKey = OfferMerge.FoldKey(
                hotelId, query.DepartureCityId, incoming.DepartureDate, incoming.Nights,
                incoming.RoomTypeCode, incoming.RoomName, mealCode, incoming.Adults, incoming.ChildAges, incoming.FlightIncluded);

            var sameSource = existing.FirstOrDefault(o => o.MergeKey == mergeKey && o.SourceId == source.Id);
            if (sameSource is not null)
            {
                var freshness = TimeSpan.FromMinutes(Math.Max(1, _options.OfferFreshnessMinutes));
                var actualizedFresh = sameSource.ActualizedUntil is { } until && until > _clock.GetUtcNow();
                if (actualizedFresh)
                    continue;
                if (sameSource.PriceRub <= price && OfferChoice.IsFresh(sameSource, _clock.GetUtcNow(), freshness))
                    continue;
                sameSource.PriceRub = price;
                sameSource.ReceivedAt = _clock.GetUtcNow();
                sameSource.PublicJson = JsonSerializer.Serialize(new OfferPublicDto(
                    sameSource.OfferId, hotelId, hotel.Name, incoming.DepartureDate, incoming.Nights, incoming.RoomName,
                    mealName, incoming.FlightIncluded, price, AvailabilityText(incoming.Hotel), incoming.InstantConfirm), Json);
                sameSource.StaffJson = JsonSerializer.Serialize(new OfferStaffDto(
                    sameSource.OfferId, hotelId, hotel.Name, incoming.DepartureDate, incoming.Nights, incoming.RoomName,
                    mealName, incoming.FlightIncluded, price, AvailabilityText(incoming.Hotel), incoming.InstantConfirm,
                    new NamedCodeDto(source.Code, source.Name),
                    new NamedCodeDto(incoming.OperatorCode, op.Name),
                    incoming.SourceOfferRef,
                    incoming.SourceTourUrl,
                    []), Json);
                _metrics.RecordOfferMerged();
                continue;
            }
            else if (existing.Any(o => o.MergeKey == mergeKey))
            {
                _metrics.RecordOfferMerged();
            }

            session.NextOfferSeq++;
            var offerId = Guid.NewGuid();
            var availability = AvailabilityText(incoming.Hotel);
            var publicDto = new OfferPublicDto(
                offerId, hotelId, hotel.Name, incoming.DepartureDate, incoming.Nights, incoming.RoomName,
                mealName, incoming.FlightIncluded, price, availability, incoming.InstantConfirm);
            var staffDto = new OfferStaffDto(
                offerId, hotelId, hotel.Name, incoming.DepartureDate, incoming.Nights, incoming.RoomName,
                mealName, incoming.FlightIncluded, price, availability, incoming.InstantConfirm,
                new NamedCodeDto(source.Code, source.Name),
                new NamedCodeDto(incoming.OperatorCode, op.Name),
                incoming.SourceOfferRef,
                incoming.SourceTourUrl,
                []);

            var row = new SearchOffer
            {
                OfferId = offerId,
                SessionId = sessionId,
                MergeKey = mergeKey,
                FoldKey = foldKey,
                HotelId = hotelId,
                SourceId = source.Id,
                OperatorId = operatorId,
                PriceRub = price,
                PublicJson = JsonSerializer.Serialize(publicDto, Json),
                StaffJson = JsonSerializer.Serialize(staffDto, Json),
                ReceivedAt = _clock.GetUtcNow(),
                ArrivalSeq = session.NextOfferSeq
            };
            db.SearchOffers.Add(row);
            existing.Add(row);
        }

        // Скрытый ранее вариант, ставший видимым, должен появиться после уже выданного курсора.
        foreach (var visible in FoldClient(SelectVisible(existing, priorities)))
        {
            if (previousOffers.Contains(visible.OfferId)
                && (!previousVisible.TryGetValue(visible.FoldKey, out var previousId) || previousId != visible.OfferId))
            {
                session.NextOfferSeq++;
                visible.ArrivalSeq = session.NextOfferSeq;
            }
        }

        // Удаление выполняется до вставки замены с тем же уникальным ключом источника.
        var deletedIds = removed
            .Where(o => db.Entry(o).State == EntityState.Deleted)
            .Select(o => o.OfferId)
            .ToArray();
        if (deletedIds.Length > 0)
        {
            await db.SearchOffers.Where(o => deletedIds.Contains(o.OfferId)).ExecuteDeleteAsync(cancellationToken);
            foreach (var o in removed)
            {
                if (db.Entry(o).State == EntityState.Deleted)
                    db.Entry(o).State = EntityState.Detached;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    private List<SearchOffer> SelectVisible(List<SearchOffer> offers, IReadOnlyDictionary<Guid, int> priorities)
        => SelectVisibleAt(offers, priorities, _clock.GetUtcNow());

    private List<SearchOffer> SelectVisibleAt(List<SearchOffer> offers, IReadOnlyDictionary<Guid, int> priorities, DateTimeOffset now)
    {
        var freshness = TimeSpan.FromMinutes(Math.Max(1, _options.OfferFreshnessMinutes));
        return offers
            .GroupBy(o => o.MergeKey)
            .Select(g => OfferChoice.Pick(g.ToList(), priorities, now, freshness))
            .ToList();
    }

    private static List<SearchOffer> FoldClient(List<SearchOffer> offers)
        => offers
            .GroupBy(o => o.FoldKey)
            .Select(g => g.OrderBy(o => o.PriceRub).ThenBy(o => o.OfferId).First())
            .OrderBy(o => o.ArrivalSeq)
            .ThenBy(o => o.OfferId)
            .ToList();

    private static (long Seq, Guid OfferId) ParseCursor(string after, List<SearchOffer> offers)
    {
        var parts = after.Split('_');
        if (parts.Length is not (2 or 3)
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var first)
            || !Guid.TryParse(parts[1], out var afterId))
            throw new AppValidationException("Некорректный курсор поиска.");
        _ = CursorTime(after);

        if (first > 1_000_000_000_000_000)
        {
            var previous = offers.FirstOrDefault(o => o.OfferId == afterId);
            if (previous is not null)
                return (previous.ArrivalSeq, afterId);

            // Старый курсор ссылался на заменённое предложение: продолжаем с его прежней позиции по времени.
            var next = offers
                .Where(o => o.ReceivedAt.UtcTicks > first
                    || (o.ReceivedAt.UtcTicks == first && o.OfferId.CompareTo(afterId) > 0))
                .OrderBy(o => o.ReceivedAt)
                .ThenBy(o => o.OfferId)
                .FirstOrDefault();
            if (next is not null)
                return (Math.Max(0, next.ArrivalSeq - 1), Guid.Empty);

            return (offers.Count == 0 ? 0 : offers.Max(o => o.ArrivalSeq), afterId);
        }

        return (first, afterId);
    }

    private static string FormatCursor(long seq, Guid offerId, DateTimeOffset readAt)
        => string.Create(CultureInfo.InvariantCulture, $"{seq}_{offerId:N}_{readAt.UtcTicks}");

    private static DateTimeOffset? CursorTime(string after)
    {
        var parts = after.Split('_');
        if (parts.Length < 3)
            return null;
        if (parts.Length != 3
            || !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks > DateTimeOffset.MaxValue.UtcTicks)
            throw new AppValidationException("Некорректный курсор поиска.");
        return new DateTimeOffset(ticks, TimeSpan.Zero);
    }

    // Прошедшее время может сделать видимым вариант, который уже остался позади курсора.
    private List<SearchOffer> ExpiredVisibilityChanged(
        List<SearchOffer> offers,
        IReadOnlyDictionary<Guid, int> priorities,
        DateTimeOffset then,
        List<SearchOffer> current,
        long seq,
        Guid afterId)
    {
        var previous = FoldClient(SelectVisibleAt(offers, priorities, then))
            .ToDictionary(o => o.FoldKey, o => o.OfferId);
        return current.Where(o =>
                previous.TryGetValue(o.FoldKey, out var id)
                && id != o.OfferId
                && (o.ArrivalSeq < seq || (o.ArrivalSeq == seq && o.OfferId.CompareTo(afterId) <= 0)))
            .OrderBy(o => o.ArrivalSeq)
            .ToList();
    }

    private async Task<Dictionary<string, Guid>> CaptureVisibilityAsync(
        SupplierDbContext db, Guid sessionId, CancellationToken cancellationToken)
    {
        var offers = await db.SearchOffers.Where(o => o.SessionId == sessionId).ToListAsync(cancellationToken);
        var priorities = await db.Sources.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Priority, cancellationToken);
        return FoldClient(SelectVisible(offers, priorities)).ToDictionary(o => o.FoldKey, o => o.OfferId);
    }

    private async Task MoveNewlyVisibleAsync(
        SupplierDbContext db, Guid sessionId, Dictionary<string, Guid> previous, CancellationToken cancellationToken)
    {
        var offers = await db.SearchOffers.Where(o => o.SessionId == sessionId).ToListAsync(cancellationToken);
        var priorities = await db.Sources.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Priority, cancellationToken);
        var changed = FoldClient(SelectVisible(offers, priorities))
            .Where(o => !previous.TryGetValue(o.FoldKey, out var id) || id != o.OfferId)
            .ToList();
        if (changed.Count == 0)
            return;

        var session = await db.SearchSessions.FirstAsync(s => s.Id == sessionId, cancellationToken);
        foreach (var visible in changed)
        {
            session.NextOfferSeq++;
            visible.ArrivalSeq = session.NextOfferSeq;
        }
    }

    private static string ResolveMealCode(
        string sourceMeal,
        List<SourceDictionaryMap> mealMaps,
        Dictionary<Guid, MealType> meals)
    {
        var map = mealMaps.FirstOrDefault(m => string.Equals(m.SourceCode, sourceMeal, StringComparison.OrdinalIgnoreCase));
        if (map?.TargetId is { } target && meals.TryGetValue(target, out var mapped))
            return mapped.Code;
        if (meals.Values.Any(m => string.Equals(m.Code, sourceMeal, StringComparison.OrdinalIgnoreCase)))
            return sourceMeal.Trim().ToUpperInvariant();
        return MealCodes.Other;
    }

    private async Task<SearchSession?> FindLiveAsync(string queryKey, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var now = _clock.GetUtcNow();
        var live = await db.SearchSessions.AsNoTracking()
            .Where(s => s.QueryKey == queryKey && s.ExpiresAt > now)
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (live is not null)
            _cache.Put(live);
        return live;
    }

    private void EnsureExecutor(SearchSession session)
    {
        if (session.Status is not "running")
            return;
        if (_active.TryAdd(session.Id, 0))
            _queue.Enqueue(session.Id);
    }

    private async Task<SearchSession> LoadLiveSessionAsync(Guid searchId, CancellationToken cancellationToken)
    {
        if (_cache.TryGet(searchId, out var cached))
            return cached;

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var session = await db.SearchSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == searchId, cancellationToken);
        if (session is null || session.ExpiresAt <= _clock.GetUtcNow())
            throw new NotFoundException("Сессия поиска не найдена.");
        _cache.Put(session);
        return session;
    }

    private async Task UpdateProgressAsync(Guid sessionId, int progress, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.SearchSessions
            .Where(s => s.Id == sessionId && s.Status == "running" && s.Progress < progress)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Progress, progress), cancellationToken);
        var session = await db.SearchSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is not null)
            _cache.Put(session);
    }

    private async Task CompleteAsync(Guid sessionId, int progress, string status, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var session = await db.SearchSessions.FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is null)
            return;
        session.Progress = progress;
        session.Status = status;
        await db.SaveChangesAsync(cancellationToken);
        _cache.Put(session);
        _metrics.RecordSearchSessions(-1);
    }

    private async Task<NormalizedQuery> ValidateAndNormalizeAsync(SearchQueryRequest query, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
        var maxDate = today.AddDays(_options.MaxDepartureDays);
        if (query.DateFrom < today || query.DateTo < query.DateFrom || query.DateTo > maxDate)
            throw new AppValidationException("Даты вылета должны быть в пределах 365 дней.");
        if (query.NightsFrom < 1 || query.NightsTo > 30 || query.NightsFrom > query.NightsTo)
            throw new AppValidationException("Число ночей должно быть от 1 до 30.");
        if (query.Adults < 1 || query.Adults > 6)
            throw new AppValidationException("Число взрослых должно быть от 1 до 6.");

        var children = (query.ChildAges ?? []).ToArray();
        if (children.Length > 3)
            throw new AppValidationException("Можно указать не больше трёх детей.");
        if (children.Any(age => age < 0 || age > 17))
            throw new AppValidationException("Возраст ребёнка должен быть от 0 до 17.");

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        if (!await db.Countries.AnyAsync(c => c.Id == query.CountryId, cancellationToken))
            throw new AppValidationException("Страна не найдена.");
        if (!await db.DepartureCities.AnyAsync(c => c.Id == query.DepartureCityId, cancellationToken))
            throw new AppValidationException("Город вылета не найден.");

        var resortIds = (query.ResortIds ?? []).Distinct().OrderBy(x => x).ToArray();
        if (resortIds.Length > 0)
        {
            var found = await db.Resorts.CountAsync(r => resortIds.Contains(r.Id) && r.CountryId == query.CountryId, cancellationToken);
            if (found != resortIds.Length)
                throw new AppValidationException("Курорт не найден.");
        }

        var hotelIds = (query.HotelIds ?? []).Distinct().OrderBy(x => x).ToArray();
        if (hotelIds.Length > 0)
        {
            var found = await db.Hotels.CountAsync(h => hotelIds.Contains(h.Id) && h.CountryId == query.CountryId, cancellationToken);
            if (found != hotelIds.Length)
                throw new AppValidationException("Отель не найден.");
        }

        var mealIds = (query.Meals ?? []).Distinct().OrderBy(x => x).ToArray();
        if (mealIds.Length > 0)
        {
            var found = await db.MealTypes.CountAsync(m => mealIds.Contains(m.Id), cancellationToken);
            if (found != mealIds.Length)
                throw new AppValidationException("Тип питания не найден.");
        }

        return new NormalizedQuery(
            query.DepartureCityId,
            query.CountryId,
            resortIds,
            hotelIds,
            query.DateFrom,
            query.DateTo,
            query.NightsFrom,
            query.NightsTo,
            query.Adults,
            children.OrderBy(x => x).ToArray(),
            mealIds,
            query.StarsFrom);
    }

    private static async Task<SourceSearchQuery?> MapQueryAsync(
        SupplierDbContext db, Guid sourceId, NormalizedQuery query, CancellationToken cancellationToken)
    {
        var country = await SourceCodeAsync(db, sourceId, DictionaryMapKinds.Country, query.CountryId, cancellationToken);
        var city = await SourceCodeAsync(db, sourceId, DictionaryMapKinds.DepartureCity, query.DepartureCityId, cancellationToken);
        if (country is null || city is null)
            return null;

        var resorts = new List<string>();
        foreach (var id in query.ResortIds)
        {
            var code = await SourceCodeAsync(db, sourceId, DictionaryMapKinds.Resort, id, cancellationToken);
            if (code is not null)
                resorts.Add(code);
        }

        if (query.ResortIds.Count > 0 && resorts.Count == 0)
            return null;

        var hotels = new List<string>();
        if (query.HotelIds.Count > 0)
        {
            hotels = await db.HotelMappings.AsNoTracking()
                .Where(m => m.SourceId == sourceId && m.HotelId != null && query.HotelIds.Contains(m.HotelId.Value))
                .Select(m => m.SourceHotelCode)
                .ToListAsync(cancellationToken);
            if (hotels.Count == 0)
                return null;
        }

        var meals = new List<string>();
        if (query.MealIds.Count > 0)
        {
            meals = await db.SourceDictionaryMaps.AsNoTracking()
                .Where(m => m.SourceId == sourceId && m.Kind == DictionaryMapKinds.Meal && m.TargetId != null
                            && query.MealIds.Contains(m.TargetId.Value)
                            && (m.State == MappingStates.Auto || m.State == MappingStates.Confirmed))
                .Select(m => m.SourceCode)
                .Distinct()
                .ToListAsync(cancellationToken);
            if (meals.Count == 0)
                return null;
        }

        return new SourceSearchQuery(
            city, country, resorts, hotels, query.DateFrom, query.DateTo,
            query.NightsFrom, query.NightsTo, query.Adults, query.ChildAges, meals, query.StarsFrom);
    }

    private static async Task<string?> SourceCodeAsync(
        SupplierDbContext db, Guid sourceId, string kind, Guid targetId, CancellationToken cancellationToken)
        => await db.SourceDictionaryMaps.AsNoTracking()
            .Where(m => m.SourceId == sourceId && m.Kind == kind && m.TargetId == targetId
                        && (m.State == MappingStates.Auto || m.State == MappingStates.Confirmed))
            .Select(m => m.SourceCode)
            .FirstOrDefaultAsync(cancellationToken);

    private static string AvailabilityText(Availability availability) => availability switch
    {
        Availability.Available => "available",
        Availability.OnRequest => "on_request",
        Availability.None => "none",
        _ => "unknown"
    };

    private static string FlightAvailabilityText(SourceOffer? offer)
    {
        if (offer is null)
            return "unknown";
        return AvailabilityText(WorseAvailability(offer.FlightThere, offer.FlightBack));
    }

    private static Availability WorseAvailability(Availability left, Availability right)
        => AvailabilityRank(left) >= AvailabilityRank(right) ? left : right;

    private static int AvailabilityRank(Availability availability) => availability switch
    {
        Availability.None => 3,
        Availability.OnRequest => 2,
        Availability.Unknown => 1,
        _ => 0
    };

    private sealed record NormalizedQuery(
        Guid DepartureCityId,
        Guid CountryId,
        IReadOnlyList<Guid> ResortIds,
        IReadOnlyList<Guid> HotelIds,
        DateOnly DateFrom,
        DateOnly DateTo,
        int NightsFrom,
        int NightsTo,
        int Adults,
        IReadOnlyList<int> ChildAges,
        IReadOnlyList<Guid> MealIds,
        int? StarsFrom)
    {
        public string Canonical => JsonSerializer.Serialize(
            new CanonicalQuery(
                DepartureCityId, CountryId, ResortIds, HotelIds, DateFrom, DateTo,
                NightsFrom, NightsTo, Adults, ChildAges, MealIds, StarsFrom),
            Json);

        public static NormalizedQuery Parse(string json)
        {
            var parsed = JsonSerializer.Deserialize<CanonicalQuery>(json, Json)
                ?? throw new AppValidationException("Запрос поиска повреждён.");
            return new NormalizedQuery(
                parsed.DepartureCityId, parsed.CountryId, parsed.ResortIds, parsed.HotelIds,
                parsed.DateFrom, parsed.DateTo, parsed.NightsFrom, parsed.NightsTo, parsed.Adults,
                parsed.ChildAges, parsed.MealIds, parsed.StarsFrom);
        }
    }

    private sealed record CanonicalQuery(
        Guid DepartureCityId,
        Guid CountryId,
        IReadOnlyList<Guid> ResortIds,
        IReadOnlyList<Guid> HotelIds,
        DateOnly DateFrom,
        DateOnly DateTo,
        int NightsFrom,
        int NightsTo,
        int Adults,
        IReadOnlyList<int> ChildAges,
        IReadOnlyList<Guid> MealIds,
        int? StarsFrom);
}
