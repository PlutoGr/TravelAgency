using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Dictionaries;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Application.PriceFrom;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.Hosting;

public sealed class SourceHost : ISourceHost, IAsyncDisposable
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ISourceRegistry _registry;
    private readonly ISourceCredentialReader _credentials;
    private readonly IPriceFromCollector _priceFrom;
    private readonly SupplierMetrics _metrics;
    private readonly TimeProvider _clock;
    private readonly SourceHostOptions _options;
    private readonly ILogger<SourceHost> _logger;
    private readonly ConcurrentDictionary<Guid, SourceRuntime> _runtimes = new();
    private readonly object _runtimeLock = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _budgetLocks = new();
    private readonly ConcurrentDictionary<Guid, byte> _liveRuns = new();
    private static readonly AsyncLocal<RequestCounter?> RunRequestCounter = new();

    public SourceHost(
        IServiceScopeFactory scopes,
        ISourceRegistry registry,
        ISourceCredentialReader credentials,
        IPriceFromCollector priceFrom,
        SupplierMetrics metrics,
        TimeProvider clock,
        IOptions<SourceHostOptions> options,
        ILogger<SourceHost> logger)
    {
        _scopes = scopes;
        _registry = registry;
        _credentials = credentials;
        _priceFrom = priceFrom;
        _metrics = metrics;
        _clock = clock;
        _options = options.Value;
        _logger = logger;
    }

    public async Task ReloadAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var sources = await db.Sources.AsNoTracking().ToListAsync(cancellationToken);
        foreach (var source in sources)
        {
            var runtime = GetOrCreateRuntime(source);
            runtime.SetConcurrency(source.MaxConcurrentSearches);
        }
    }

    public async Task<T> ExecuteAsync<T>(
        Guid sourceId,
        BudgetShareKind share,
        string method,
        SourceCapabilities requiredCapability,
        Func<ISourceAdapter, CancellationToken, Task<T>> call,
        CancellationToken cancellationToken,
        int reservedStarts = 1)
    {
        var source = await LoadSourceAsync(sourceId, cancellationToken);
        EnsureCallable(source, method, SourceCallScope.AllowsDisabledLoad);

        var adapter = _registry.FindAdapter(source.AdapterType)
            ?? throw new SourceContractException($"Переходник {source.AdapterType} не зарегистрирован.");

        if (requiredCapability != SourceCapabilities.None && !adapter.Capabilities.HasFlag(requiredCapability))
            throw new NotSupportedException($"Источник {source.Code} не умеет {requiredCapability}.");

        var runtime = GetOrCreateRuntime(source);
        if (!runtime.TryAdmit(_options.QueueCapacity))
            throw new SourceQueueFullException("Очередь источника переполнена.", _options.QueueRetryAfterSeconds);

        var work = new HostWorkItem<T>(share, method, call, cancellationToken, RunRequestCounter.Value, reservedStarts,
            SourceCallScope.AllowsDisabledLoad);
        if (!runtime.Queue.Writer.TryWrite(work))
        {
            runtime.ReleaseAdmit();
            throw new SourceQueueFullException("Очередь источника переполнена.", _options.QueueRetryAfterSeconds);
        }

        _ = ReleaseAdmitWhenDoneAsync(runtime, work.Completion.Task);
        return await work.Completion.Task.WaitAsync(cancellationToken);
    }

    private static async Task ReleaseAdmitWhenDoneAsync(SourceRuntime runtime, Task completion)
    {
        try
        {
            await completion.ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
        finally
        {
            runtime.ReleaseAdmit();
        }
    }

    public async Task<Guid> StartRunAsync(Guid sourceId, string jobKind, CancellationToken cancellationToken)
    {
        if (!JobKinds.IsKnown(jobKind))
            throw new AppValidationException("Неизвестный вид задачи.");

        var source = await LoadSourceAsync(sourceId, cancellationToken);
        EnsureManualRunAllowed(source, jobKind);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var runId = Guid.NewGuid();
            await using var scope = _scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var running = await FindRunningAsync(db, source.Id, jobKind, cancellationToken);
            if (running is not null)
            {
                if (_liveRuns.ContainsKey(running.Id))
                    return running.Id;
                await MarkInterruptedAsync(db, running.Id, cancellationToken);
                continue;
            }

            _liveRuns[runId] = 0;
            db.Runs.Add(new SourceRun
            {
                Id = runId,
                SourceId = source.Id,
                JobKind = jobKind,
                StartedAt = _clock.GetUtcNow(),
                Status = RunStatuses.Running
            });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                _liveRuns.TryRemove(runId, out _);
                continue;
            }
            catch
            {
                _liveRuns.TryRemove(runId, out _);
                throw;
            }

            var counter = new RequestCounter();
            _ = Task.Run(() => ExecuteRunAsync(runId, source.Id, jobKind, counter), CancellationToken.None);
            return runId;
        }

        await using (var scope = _scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var running = await FindRunningAsync(db, source.Id, jobKind, cancellationToken);
            if (running is not null && _liveRuns.ContainsKey(running.Id))
                return running.Id;
        }

        throw new SourceUnavailableException("Не удалось начать запуск источника.");
    }

    private static async Task<SourceRun?> FindRunningAsync(
        SupplierDbContext db, Guid sourceId, string jobKind, CancellationToken cancellationToken)
        => await db.Runs.AsNoTracking()
            .Where(r => r.SourceId == sourceId && r.JobKind == jobKind && r.Status == RunStatuses.Running)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task MarkInterruptedAsync(SupplierDbContext db, Guid runId, CancellationToken cancellationToken)
    {
        var run = await db.Runs.FirstOrDefaultAsync(r => r.Id == runId && r.Status == RunStatuses.Running, cancellationToken);
        if (run is null)
            return;
        run.Status = RunStatuses.Failed;
        run.FinishedAt = _clock.GetUtcNow();
        run.ErrorKind = SourceErrorKinds.Unavailable;
        run.ErrorMessage = "Запуск прерван: активной задачи в процессе нет.";
        await db.SaveChangesAsync(cancellationToken);
    }

    private static bool IsUniqueViolation(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres && postgres.SqlState == PostgresErrorCodes.UniqueViolation)
                return true;
        }

        return false;
    }

    internal async Task ExecuteRunAsync(Guid runId, Guid sourceId, string jobKind, RequestCounter counter)
    {
        RunRequestCounter.Value = counter;
        var itemsIn = 0;
        var itemsUpserted = 0;
        var requests = 0;
        string? errorKind = null;
        string? errorMessage = null;
        var status = RunStatuses.Succeeded;

        try
        {
            var source = await LoadSourceAsync(sourceId, CancellationToken.None);
            var adapter = _registry.FindAdapter(source.AdapterType);
            if (adapter is null)
                throw new SourceContractException($"Переходник {source.AdapterType} не зарегистрирован.");

            using var disabledLoad = AllowsDisabledLoad(source, jobKind)
                ? SourceCallScope.AllowDisabledLoad()
                : null;

            switch (jobKind)
            {
                case JobKinds.Health:
                    var health = await ExecuteAsync(sourceId, BudgetShareKind.Background, "CheckHealth",
                        SourceCapabilities.None, (a, ct) => a.CheckHealthAsync(ct), CancellationToken.None);
                    requests++;
                    itemsIn = health.Ok ? 1 : 0;
                    if (!health.Ok)
                    {
                        status = RunStatuses.Failed;
                        errorKind = SourceErrorKinds.Unavailable;
                        errorMessage = Sanitize(source.Code, health.Message);
                    }
                    break;
                case JobKinds.Dictionaries:
                    EnsureCapability(adapter, SourceCapabilities.Dictionaries);
                    itemsUpserted += await IngestReferenceAsync(sourceId, adapter, dictionaries: true, hotels: false,
                        () => requests++, n => itemsIn += n);
                    break;
                case JobKinds.Hotels:
                    EnsureCapability(adapter, SourceCapabilities.Hotels);
                    itemsUpserted += await IngestReferenceAsync(sourceId, adapter,
                        dictionaries: adapter.Capabilities.HasFlag(SourceCapabilities.Dictionaries), hotels: true,
                        () => requests++, n => itemsIn += n);
                    break;
                case JobKinds.PriceFrom:
                    var collected = await _priceFrom.CollectPriceFromAsync(sourceId, CancellationToken.None);
                    requests += collected.RequestsUsed;
                    itemsIn += collected.ItemsIn;
                    itemsUpserted += collected.ItemsUpserted;
                    break;
                case JobKinds.HotOffers:
                    EnsureCapability(adapter, SourceCapabilities.HotOffers);
                    var hot = await _priceFrom.CollectHotOffersAsync(sourceId, CancellationToken.None);
                    requests += hot.RequestsUsed;
                    itemsIn += hot.ItemsIn;
                    itemsUpserted += hot.ItemsUpserted;
                    break;
                case JobKinds.HotelDetails:
                    // Конвейер загрузки описаний относится к #598: запуск принимается и не отклоняется.
                    EnsureCapability(adapter, SourceCapabilities.HotelDetails);
                    break;
            }
        }
        catch (Exception ex)
        {
            status = RunStatuses.Failed;
            errorKind = Classify(ex);
            try
            {
                errorMessage = await SanitizeForSourceAsync(sourceId, ex.Message);
            }
            catch (Exception)
            {
                errorMessage = "сообщение скрыто";
            }

            _logger.LogWarning("Запуск {RunId} источника {SourceId} завершился ошибкой {ErrorKind}", runId, sourceId, errorKind);
        }
        finally
        {
            try
            {
                await FinishRunAsync(runId, status, itemsIn, itemsUpserted, Math.Max(requests, counter.Value), errorKind, errorMessage);
            }
            finally
            {
                _liveRuns.TryRemove(runId, out _);
            }
        }
    }

    private async Task<int> IngestReferenceAsync(
        Guid sourceId,
        ISourceAdapter adapter,
        bool dictionaries,
        bool hotels,
        Action countRequest,
        Action<int> countItems)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var ingest = scope.ServiceProvider.GetRequiredService<IReferenceIngestor>();
        var upserted = 0;
        await ingest.ExecuteExclusiveAsync(sourceId, async ct =>
        {
            if (dictionaries)
            {
                upserted += await ingest.IngestDictionariesAsync(sourceId, async (kind, cursor, token) =>
                {
                    var page = await ExecuteAsync(sourceId, BudgetShareKind.Background, "GetDictionary",
                        SourceCapabilities.Dictionaries, (a, inner) => a.GetDictionaryAsync(kind, cursor, inner), token);
                    countRequest();
                    countItems(page.Items.Count);
                    return page;
                }, ct);
            }

            if (hotels)
            {
                upserted += await ingest.IngestHotelsAsync(sourceId, async (cursor, token) =>
                {
                    var page = await ExecuteAsync(sourceId, BudgetShareKind.Background, "GetHotels",
                        SourceCapabilities.Hotels, (a, inner) => a.GetHotelsAsync(null, cursor, inner), token);
                    countRequest();
                    countItems(page.Items.Count);
                    return page;
                }, ct);
            }
        }, CancellationToken.None);
        return upserted;
    }

    private async Task FinishRunAsync(
        Guid runId, string status, int itemsIn, int itemsUpserted, int requests, string? errorKind, string? errorMessage)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                await using var finish = _scopes.CreateAsyncScope();
                var finishDb = finish.ServiceProvider.GetRequiredService<SupplierDbContext>();
                var run = await finishDb.Runs.FirstAsync(r => r.Id == runId);
                run.FinishedAt = _clock.GetUtcNow();
                run.Status = status;
                run.ItemsIn = itemsIn;
                run.ItemsUpserted = itemsUpserted;
                run.RequestsUsed = requests;
                run.ErrorKind = errorKind;
                run.ErrorMessage = Truncate(errorMessage, 1000);
                await finishDb.SaveChangesAsync();
                return;
            }
            catch (Exception ex) when (attempt < 3)
            {
                _logger.LogWarning(ex, "Не удалось закрыть запуск {RunId}, повтор {Attempt}", runId, attempt);
            }
        }
    }

    private SourceRuntime GetOrCreateRuntime(Source source)
    {
        if (_runtimes.TryGetValue(source.Id, out var existing))
        {
            existing.SetConcurrency(source.MaxConcurrentSearches);
            return existing;
        }

        lock (_runtimeLock)
        {
            var runtime = _runtimes.GetOrAdd(source.Id, id => new SourceRuntime(
                id, _options.QueueCapacity, Math.Max(1, source.MaxConcurrentSearches), ProcessAsync));
            runtime.SetConcurrency(source.MaxConcurrentSearches);
            return runtime;
        }
    }

    internal void ResetLimitsForTests()
    {
        foreach (var runtime in _runtimes.Values)
            runtime.ResetLimits();
    }

    internal int AdmittedForTests(Guid sourceId)
        => _runtimes.TryGetValue(sourceId, out var runtime) ? runtime.Admitted : 0;

    internal int PendingForTests(Guid sourceId)
        => _runtimes.TryGetValue(sourceId, out var runtime) ? runtime.Pending : 0;

    internal int SearchWindowCountForTests(Guid sourceId)
    {
        if (!_runtimes.TryGetValue(sourceId, out var runtime))
            return 0;
        lock (runtime.RateLock)
            return runtime.SearchWindow.Count;
    }

    private async Task ProcessAsync(Guid sourceId, IHostWorkItem item)
    {
        try
        {
            if (item.CancellationToken.IsCancellationRequested)
            {
                item.SetException(new OperationCanceledException(item.CancellationToken));
                return;
            }

            var result = await InvokeWithPolicyAsync(sourceId, item);
            item.SetResult(result);
        }
        catch (Exception ex)
        {
            item.SetException(ex);
        }
    }

    private async Task<object?> InvokeWithPolicyAsync(Guid sourceId, IHostWorkItem item)
    {
        var source = await LoadSourceAsync(sourceId, item.CancellationToken);
        EnsureCallable(source, item.Method, item.AllowDisabledLoad);
        var runtime = GetOrCreateRuntime(source);
        var adapter = _registry.FindAdapter(source.AdapterType)
            ?? throw new SourceContractException($"Переходник {source.AdapterType} не зарегистрирован.");

        await runtime.Concurrency.WaitAsync(item.CancellationToken);
        try
        {
            var delays = _options.RetryDelaysSeconds;
            var maxAttempts = 1 + Math.Min(_options.MaxRetries, delays.Length);
            Exception? last = null;
            var tourvisor = IsTourvisor(source);
            var chargeDaily = !tourvisor || ChargesTourvisorBudget(item.Method);
            var reserved = 0;
            var charged = 0;
            DateOnly? budgetDay = null;
            using TourvisorCallSink? sink = tourvisor
                ? new TourvisorCallSink(this, runtime, source, item.Share, item.CancellationToken, _options.AdapterTimeoutSeconds)
                : null;
            if (tourvisor && chargeDaily)
            {
                reserved = Math.Max(1, item.ReservedStarts);
                budgetDay = await ReserveBudgetAsync(source, item.Share, reserved, item.CancellationToken);
                charged = reserved;
            }

            try
            {
                for (var attempt = 1; attempt <= maxAttempts; attempt++)
                {
                    source = await LoadSourceAsync(sourceId, item.CancellationToken);
                    EnsureCallable(source, item.Method, item.AllowDisabledLoad);
                    if (!tourvisor)
                        await WaitForRateSlotAsync(runtime, source, item.CancellationToken);
                    if (!tourvisor)
                        await ConsumeBudgetAsync(source, item.Share, item.CancellationToken);
                    item.Counter?.Increment();
                    sink?.BeginAttempt();
                    using var callScope = sink is null ? null : SourceCallScope.Push(sink);

                    var started = Stopwatch.GetTimestamp();
                    try
                    {
                        using var timeout = new CancellationTokenSource(
                            TimeSpan.FromSeconds(_options.AdapterTimeoutSeconds),
                            tourvisor ? TimeProvider.System : _clock);
                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                            item.CancellationToken,
                            tourvisor ? sink!.AttemptToken : timeout.Token);
                        var value = await item.InvokeAsync(adapter, linked.Token);
                        var latency = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                        _metrics.RecordRequest(source.Code, item.Method, "ok", latency);
                        _logger.LogInformation(
                            "Вызов переходника {Source} {Method} {DurationMs} {Outcome} бюджет {Share}",
                            source.Code, item.Method, (int)latency, "ok", item.Share.ToStoreName());
                        await ResetFailuresAsync(source.Id);
                        if (sink is not null && chargeDaily && sink.Consumed == 0)
                            sink.ConsumeFallback(reserved);
                        if (tourvisor && chargeDaily && sink is not null && sink.Consumed > charged)
                        {
                            var extra = sink.Consumed - charged;
                            await ChargePerformedStartsAsync(source, item.Share, extra, budgetDay);
                            charged += extra;
                        }
                        return value;
                    }
                    catch (OperationCanceledException) when (!item.CancellationToken.IsCancellationRequested)
                    {
                        last = new SourceTimeoutException("Таймаут вызова переходника.");
                        RecordFailure(source, item, started, "timeout");
                    }
                    catch (SourceCircuitOpenException)
                    {
                        throw;
                    }
                    catch (SourceBudgetExceededException)
                    {
                        throw;
                    }
                    catch (SourceDisabledException)
                    {
                        throw;
                    }
                    catch (SourceRateLimitedException ex)
                    {
                        RecordFailure(source, item, started, "rate_limited");
                        await PauseUntilWindowResetAsync(source, runtime, ex);
                        throw;
                    }
                    catch (SourceContractException)
                    {
                        RecordFailure(source, item, started, "contract");
                        throw;
                    }
                    catch (SourceUnavailableException ex)
                    {
                        last = ex;
                        RecordFailure(source, item, started, "unavailable");
                    }
                    catch (NotSupportedException)
                    {
                        throw;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        last = new SourceContractException("Ответ источника не по контракту.", ex);
                        RecordFailure(source, item, started, "contract");
                        throw last;
                    }

                    if (tourvisor && chargeDaily && sink is not null && sink.Consumed > charged)
                    {
                        var extra = sink.Consumed - charged;
                        await ChargePerformedStartsAsync(source, item.Share, extra, budgetDay);
                        charged += extra;
                    }

                    if (attempt < maxAttempts)
                        await Task.Delay(TimeSpan.FromSeconds(delays[attempt - 1]), _clock, item.CancellationToken);
                }

                await RegisterFailureAsync(source.Id);
                throw last ?? new SourceUnavailableException("Источник недоступен.");
            }
            finally
            {
                if (charged > 0)
                {
                    var consumed = sink?.Consumed ?? 0;
                    var unused = Math.Max(0, charged - consumed);
                    if (unused > 0)
                        await ReleaseBudgetAsync(source, item.Share, unused, budgetDay);
                }
            }
        }
        finally
        {
            runtime.Concurrency.Release();
        }
    }

    private void RecordFailure(Source source, IHostWorkItem item, long started, string outcome)
    {
        var latency = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        _metrics.RecordRequest(source.Code, item.Method, outcome, latency);
        _logger.LogInformation(
            "Вызов переходника {Source} {Method} {DurationMs} {Outcome} бюджет {Share}",
            source.Code, item.Method, (int)latency, outcome, item.Share.ToStoreName());
    }

    private async Task WaitForRateSlotAsync(SourceRuntime runtime, Source source, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (source.DisabledUntil is { } until && until > _clock.GetUtcNow())
                throw new SourceCircuitOpenException("Источник временно отключён.");

            TimeSpan wait;
            lock (runtime.RateLock)
            {
                var now = _clock.GetUtcNow();
                runtime.Window.RemoveAll(t => now - t >= TimeSpan.FromMinutes(1));
                if (runtime.PausedUntil is { } paused && paused > now)
                {
                    wait = paused - now;
                }
                else if (runtime.Window.Count < Math.Max(1, source.PerMinuteLimit))
                {
                    runtime.Window.Add(now);
                    return;
                }
                else
                {
                    wait = runtime.Window[0] + TimeSpan.FromMinutes(1) - now;
                }
            }

            if (wait < TimeSpan.Zero)
                wait = TimeSpan.Zero;
            await Task.Delay(wait, _clock, ct);
            source = await LoadSourceAsync(source.Id, ct);
        }
    }

    private async Task ConsumeBudgetAsync(Source source, BudgetShareKind share, CancellationToken ct)
    {
        var gate = _budgetLocks.GetOrAdd(source.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var fresh = await db.Sources.AsNoTracking().FirstAsync(s => s.Id == source.Id, ct);
            var shares = BudgetSharesParser.Parse(fresh.BudgetShares);
            var day = BudgetCalendar.LocalDay(_clock, fresh.BudgetTimezone);
            var shareName = share.ToStoreName();
            var limit = shares.LimitOf(shareName, fresh.DailyBudget);

            var visitorsUsed = await ReadUsedAsync(db, fresh.Id, day, BudgetShareNames.Visitors, ct);
            var backgroundUsed = await ReadUsedAsync(db, fresh.Id, day, BudgetShareNames.Background, ct);
            var visitorLimit = shares.LimitOf(BudgetShareNames.Visitors, fresh.DailyBudget);
            var backgroundLimit = shares.LimitOf(BudgetShareNames.Background, fresh.DailyBudget);
            var released = BudgetCalendar.IsAfterReleaseHour(_clock, fresh.BudgetTimezone, _options.BackgroundShareReleaseHour);
            var borrowed = released ? Math.Max(0, visitorsUsed - visitorLimit) : 0;

            if (share == BudgetShareKind.Visitors && released)
                limit += Math.Max(0, backgroundLimit - backgroundUsed - borrowed);
            if (share == BudgetShareKind.Background && released)
                limit = Math.Max(0, backgroundLimit - borrowed);

            var consumed = await TryIncrementAsync(db, fresh.Id, day, shareName, limit, ct);
            if (!consumed)
                throw new SourceBudgetExceededException("Доля суточного бюджета исчерпана.");

            _metrics.RecordBudget(fresh.Code, shareName);
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task<int> ReadUsedAsync(SupplierDbContext db, Guid sourceId, DateOnly day, string share, CancellationToken ct)
    {
        var row = await db.SourceBudgetDays.AsNoTracking()
            .FirstOrDefaultAsync(x => x.SourceId == sourceId && x.Day == day && x.Share == share, ct);
        return row?.Used ?? 0;
    }

    private static async Task<bool> TryIncrementAsync(
        SupplierDbContext db, Guid sourceId, DateOnly day, string share, int limit, CancellationToken ct)
        => await TryIncrementByAsync(db, sourceId, day, share, 1, limit, ct);

    private static async Task<bool> TryIncrementByAsync(
        SupplierDbContext db, Guid sourceId, DateOnly day, string share, int amount, int limit, CancellationToken ct)
    {
        if (limit <= 0 || amount <= 0 || amount > limit)
            return false;

        var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO source_budget_days (source_id, day, share, used)
            VALUES ({sourceId}, {day}, {share}, {amount})
            ON CONFLICT (source_id, day, share)
            DO UPDATE SET used = source_budget_days.used + {amount}
            WHERE source_budget_days.used + {amount} <= {limit}
            """, ct);
        return updated > 0;
    }

    private async Task<DateOnly> ReserveBudgetAsync(
        Source source, BudgetShareKind share, int amount, CancellationToken ct, DateOnly? dayOverride = null)
    {
        var gate = _budgetLocks.GetOrAdd(source.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var fresh = await db.Sources.AsNoTracking().FirstAsync(s => s.Id == source.Id, ct);
            var shares = BudgetSharesParser.Parse(fresh.BudgetShares);
            var day = dayOverride ?? BudgetCalendar.LocalDay(_clock, fresh.BudgetTimezone);
            var shareName = share.ToStoreName();
            var limit = shares.LimitOf(shareName, fresh.DailyBudget);

            var visitorsUsed = await ReadUsedAsync(db, fresh.Id, day, BudgetShareNames.Visitors, ct);
            var backgroundUsed = await ReadUsedAsync(db, fresh.Id, day, BudgetShareNames.Background, ct);
            var visitorLimit = shares.LimitOf(BudgetShareNames.Visitors, fresh.DailyBudget);
            var backgroundLimit = shares.LimitOf(BudgetShareNames.Background, fresh.DailyBudget);
            var released = BudgetCalendar.IsAfterReleaseHour(_clock, fresh.BudgetTimezone, _options.BackgroundShareReleaseHour);
            var borrowed = released ? Math.Max(0, visitorsUsed - visitorLimit) : 0;

            if (share == BudgetShareKind.Visitors && released)
                limit += Math.Max(0, backgroundLimit - backgroundUsed - borrowed);
            if (share == BudgetShareKind.Background && released)
                limit = Math.Max(0, backgroundLimit - borrowed);

            var consumed = await TryIncrementByAsync(db, fresh.Id, day, shareName, amount, limit, ct);
            if (!consumed)
                throw new SourceBudgetExceededException("Доля суточного бюджета исчерпана.");

            for (var i = 0; i < amount; i++)
                _metrics.RecordBudget(fresh.Code, shareName);
            return day;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task ChargePerformedStartsAsync(Source source, BudgetShareKind share, int amount, DateOnly? reservedDay)
    {
        // Фактически выполненные старты списываются даже сверх лимита доли:
        // обращение к источнику уже состоялось, отменить его нельзя.
        if (amount <= 0)
            return;

        var gate = _budgetLocks.GetOrAdd(source.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var day = reservedDay ?? BudgetCalendar.LocalDay(_clock, source.BudgetTimezone);
            var shareName = share.ToStoreName();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO source_budget_days (source_id, day, share, used)
                VALUES ({source.Id}, {day}, {shareName}, {amount})
                ON CONFLICT (source_id, day, share)
                DO UPDATE SET used = source_budget_days.used + {amount}
                """);
            for (var i = 0; i < amount; i++)
                _metrics.RecordBudget(source.Code, shareName);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task ReleaseBudgetAsync(Source source, BudgetShareKind share, int amount, DateOnly? reservedDay)
    {
        if (amount <= 0)
            return;

        var gate = _budgetLocks.GetOrAdd(source.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var day = reservedDay ?? BudgetCalendar.LocalDay(_clock, source.BudgetTimezone);
            var shareName = share.ToStoreName();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE source_budget_days
                SET used = GREATEST(0, used - {amount})
                WHERE source_id = {source.Id} AND day = {day} AND share = {shareName}
                """);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task WaitTourvisorHttpAsync(
        SourceRuntime runtime, Source source, SourceHttpGroup group, bool background, CancellationToken ct)
    {
        const int referenceLimit = 120;
        const int backgroundReferenceLimit = 100;
        const int searchLimit = 300;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (source.DisabledUntil is { } until && until > _clock.GetUtcNow())
                throw new SourceCircuitOpenException("Источник временно отключён.");

            TimeSpan wait;
            lock (runtime.RateLock)
            {
                var now = _clock.GetUtcNow();
                runtime.ReferenceWindow.RemoveAll(t => now - t.At >= TimeSpan.FromMinutes(1));
                runtime.SearchWindow.RemoveAll(t => now - t >= TimeSpan.FromMinutes(1));
                if (runtime.PausedUntil is { } paused && paused > now)
                {
                    wait = paused - now;
                }
                else if (group == SourceHttpGroup.Reference)
                {
                    var backgroundUsed = runtime.ReferenceWindow.Count(t => t.Background);
                    var total = runtime.ReferenceWindow.Count;
                    if (total < referenceLimit && (!background || backgroundUsed < backgroundReferenceLimit))
                    {
                        runtime.ReferenceWindow.Add((now, background));
                        return;
                    }

                    DateTimeOffset oldest;
                    if (background && backgroundUsed >= backgroundReferenceLimit)
                        oldest = runtime.ReferenceWindow.Where(t => t.Background).Select(t => t.At).Min();
                    else
                        oldest = runtime.ReferenceWindow[0].At;
                    wait = oldest + TimeSpan.FromMinutes(1) - now;
                }
                else if (runtime.SearchWindow.Count < searchLimit)
                {
                    runtime.SearchWindow.Add(now);
                    return;
                }
                else
                {
                    wait = runtime.SearchWindow[0] + TimeSpan.FromMinutes(1) - now;
                }
            }

            if (wait < TimeSpan.Zero)
                wait = TimeSpan.Zero;
            await Task.Delay(wait, _clock, ct);
            source = await LoadSourceAsync(source.Id, ct);
        }
    }

    private async Task PauseUntilWindowResetAsync(Source source, SourceRuntime runtime, SourceRateLimitedException ex)
    {
        var pause = ex.RetryAfter ?? TimeSpan.FromMinutes(1);
        var until = _clock.GetUtcNow().Add(pause);
        lock (runtime.RateLock)
            runtime.PausedUntil = until;

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var row = await db.Sources.FirstAsync(s => s.Id == source.Id);
        if (row.DisabledUntil is null || row.DisabledUntil < until)
            row.DisabledUntil = until;
        await db.SaveChangesAsync();
    }

    private async Task RegisterFailureAsync(Guid sourceId)
    {
        var gate = _budgetLocks.GetOrAdd(sourceId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var source = await db.Sources.FirstAsync(s => s.Id == sourceId);
        source.ConsecutiveFailures++;
        if (source.ConsecutiveFailures >= _options.BreakerFailureThreshold)
        {
            source.DisabledUntil = _clock.GetUtcNow().AddMinutes(_options.BreakerOpenMinutes);
            source.ConsecutiveFailures = 0;
            db.Runs.Add(new SourceRun
            {
                Id = Guid.NewGuid(),
                SourceId = source.Id,
                JobKind = JobKinds.Health,
                StartedAt = _clock.GetUtcNow(),
                FinishedAt = _clock.GetUtcNow(),
                Status = RunStatuses.Failed,
                ErrorKind = SourceErrorKinds.CircuitOpen,
                ErrorMessage = "Размыкатель отключил источник на 10 минут."
            });
            _logger.LogWarning("Размыкатель отключил источник {Source} до {Until}", source.Code, source.DisabledUntil);
        }

        await db.SaveChangesAsync();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task ResetFailuresAsync(Guid sourceId)
    {
        var gate = _budgetLocks.GetOrAdd(sourceId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var source = await db.Sources.FirstAsync(s => s.Id == sourceId);
        if (source.ConsecutiveFailures == 0 && (source.DisabledUntil is null || source.DisabledUntil <= _clock.GetUtcNow()))
            return;
        source.ConsecutiveFailures = 0;
        if (source.DisabledUntil is { } until && until <= _clock.GetUtcNow())
            source.DisabledUntil = null;
        await db.SaveChangesAsync();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<Source> LoadSourceAsync(Guid sourceId, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.Sources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sourceId, ct)
            ?? throw new NotFoundException("Источник не найден.");
    }

    private void EnsureCallable(Source source, string? method = null, bool allowDisabledLoad = false)
    {
        if (!source.Enabled)
        {
            if (!(IsTourvisor(source) && allowDisabledLoad && IsTourvisorLoadMethod(method)))
                throw new SourceDisabledException("Источник выключен.");
        }

        if (source.DisabledUntil is { } until && until > _clock.GetUtcNow())
            throw new SourceCircuitOpenException("Источник временно отключён.");
    }

    private static void EnsureManualRunAllowed(Source source, string jobKind)
    {
        if (source.Enabled || !IsTourvisor(source))
            return;
        if (jobKind is JobKinds.Dictionaries or JobKinds.Hotels or JobKinds.HotelDetails)
            return;
        throw new SourceDisabledException("Источник выключен.");
    }

    private static bool AllowsDisabledLoad(Source source, string jobKind)
        => IsTourvisor(source) && !source.Enabled
           && jobKind is JobKinds.Dictionaries or JobKinds.Hotels or JobKinds.HotelDetails;

    private static bool IsTourvisor(Source source)
        => string.Equals(source.AdapterType, "tourvisor", StringComparison.OrdinalIgnoreCase)
           || string.Equals(source.Code, "tourvisor", StringComparison.OrdinalIgnoreCase);

    private static bool ChargesTourvisorBudget(string method)
        => method is "StartSearch" or "ContinueSearch" or "Actualize";

    private static bool IsTourvisorLoadMethod(string? method)
        => method is "GetDictionary" or "GetHotels" or "GetHotelDetails";

    private static void EnsureCapability(ISourceAdapter adapter, SourceCapabilities capability)
    {
        if (!adapter.Capabilities.HasFlag(capability))
            throw new NotSupportedException($"Переходник {adapter.AdapterType} не умеет {capability}.");
    }

    private string? Sanitize(string sourceCode, string? message)
        => _credentials.Redact(sourceCode, message);

    private async Task<string?> SanitizeForSourceAsync(Guid sourceId, string? message)
    {
        try
        {
            var source = await LoadSourceAsync(sourceId, CancellationToken.None);
            return Sanitize(source.Code, message);
        }
        catch (NotFoundException)
        {
            return message;
        }
    }

    private static string Classify(Exception ex) => ex switch
    {
        SourceTimeoutException => SourceErrorKinds.Timeout,
        SourceUnavailableException => SourceErrorKinds.Unavailable,
        SourceDisabledException => SourceErrorKinds.Disabled,
        SourceRateLimitedException => SourceErrorKinds.RateLimited,
        SourceContractException => SourceErrorKinds.Contract,
        SourceBudgetExceededException => SourceErrorKinds.Budget,
        SourceCircuitOpenException => SourceErrorKinds.CircuitOpen,
        SourceQueueFullException => SourceErrorKinds.QueueFull,
        NotSupportedException => SourceErrorKinds.Contract,
        _ => SourceErrorKinds.Unavailable
    };

    private static string? Truncate(string? value, int max)
        => value is null ? null : value.Length <= max ? value : value[..max];

    public async ValueTask DisposeAsync()
    {
        foreach (var runtime in _runtimes.Values)
            await runtime.DisposeAsync();
    }

    internal sealed class RequestCounter
    {
        private int _value;
        public int Value => _value;
        public void Increment() => Interlocked.Increment(ref _value);
    }

    private interface IHostWorkItem
    {
        BudgetShareKind Share { get; }
        string Method { get; }
        CancellationToken CancellationToken { get; }
        RequestCounter? Counter { get; }
        int ReservedStarts { get; }
        bool AllowDisabledLoad { get; }
        Task<object?> InvokeAsync(ISourceAdapter adapter, CancellationToken ct);
        void SetResult(object? value);
        void SetException(Exception ex);
    }

    private sealed class HostWorkItem<T>(
        BudgetShareKind share,
        string method,
        Func<ISourceAdapter, CancellationToken, Task<T>> call,
        CancellationToken cancellationToken,
        RequestCounter? counter,
        int reservedStarts,
        bool allowDisabledLoad) : IHostWorkItem
    {
        public BudgetShareKind Share { get; } = share;
        public string Method { get; } = method;
        public CancellationToken CancellationToken { get; } = cancellationToken;
        public RequestCounter? Counter { get; } = counter;
        public int ReservedStarts { get; } = reservedStarts;
        public bool AllowDisabledLoad { get; } = allowDisabledLoad;
        public TaskCompletionSource<T> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<object?> InvokeAsync(ISourceAdapter adapter, CancellationToken ct)
            => await call(adapter, ct);

        public void SetResult(object? value) => Completion.TrySetResult((T)value!);
        public void SetException(Exception ex) => Completion.TrySetException(ex);
    }

    private sealed class TourvisorCallSink(
        SourceHost host,
        SourceRuntime runtime,
        Source source,
        BudgetShareKind share,
        CancellationToken callerToken,
        int timeoutSeconds) : ISourceCallSink, IDisposable
    {
        private int _consumed;
        private CancellationTokenSource _attempt = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        private CancellationTokenSource? _httpTimeout;
        private int _timeoutGeneration;
        public int Consumed => Volatile.Read(ref _consumed);
        public bool Background => share == BudgetShareKind.Background;
        public CancellationToken CallerToken => callerToken;
        public CancellationToken AttemptToken => _attempt.Token;

        public void BeginAttempt()
        {
            DisarmHttpTimeout();
            _attempt.Dispose();
            _attempt = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
            ArmHttpTimeout();
        }

        public async Task AccountHttpAsync(SourceHttpGroup group, CancellationToken cancellationToken)
        {
            DisarmHttpTimeout();
            await host.WaitTourvisorHttpAsync(runtime, source, group, Background, callerToken);
            ArmHttpTimeout();
        }

        private void DisarmHttpTimeout()
        {
            Interlocked.Increment(ref _timeoutGeneration);
            var timeout = _httpTimeout;
            _httpTimeout = null;
            timeout?.Dispose();
        }

        private void ArmHttpTimeout()
        {
            DisarmHttpTimeout();
            var generation = Volatile.Read(ref _timeoutGeneration);
            var target = _attempt;
            var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds)), TimeProvider.System);
            _httpTimeout = timeout;
            timeout.Token.Register(() =>
            {
                if (Volatile.Read(ref _timeoutGeneration) != generation)
                    return;
                try { target.Cancel(); }
                catch (ObjectDisposedException) { }
            });
        }

        public void ReportSearchStart() => Interlocked.Increment(ref _consumed);

        public void ReportSearchContinue() => Interlocked.Increment(ref _consumed);

        public void ConsumeFallback(int reserved) => Interlocked.Exchange(ref _consumed, Math.Max(Consumed, reserved));

        public void Dispose()
        {
            DisarmHttpTimeout();
            _attempt.Dispose();
        }
    }

    private sealed class SourceRuntime : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private readonly ConcurrentDictionary<Task, byte> _inflight = new();

        public Channel<IHostWorkItem> Queue { get; }
        public ConcurrencyGate Concurrency { get; }
        public List<DateTimeOffset> Window { get; } = [];
        public List<(DateTimeOffset At, bool Background)> ReferenceWindow { get; } = [];
        public List<DateTimeOffset> SearchWindow { get; } = [];
        public object RateLock { get; } = new();
        public DateTimeOffset? PausedUntil { get; set; }
        private int _admitted;

        public void ResetLimits()
        {
            lock (RateLock)
            {
                Window.Clear();
                ReferenceWindow.Clear();
                SearchWindow.Clear();
                PausedUntil = null;
            }
        }

        public SourceRuntime(Guid sourceId, int capacity, int concurrency, Func<Guid, IHostWorkItem, Task> processor)
        {
            Queue = Channel.CreateBounded<IHostWorkItem>(new BoundedChannelOptions(Math.Max(1, capacity))
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false
            });
            Concurrency = new ConcurrencyGate(Math.Max(1, concurrency));
            _loop = Task.Run(() => LoopAsync(sourceId, processor));
        }

        public bool TryAdmit(int capacity)
        {
            var next = Interlocked.Increment(ref _admitted);
            if (next <= Math.Max(1, capacity))
                return true;
            Interlocked.Decrement(ref _admitted);
            return false;
        }

        public void ReleaseAdmit() => Interlocked.Decrement(ref _admitted);

        public int Admitted => Volatile.Read(ref _admitted);

        public int Pending => Queue.Reader.Count + _inflight.Count;

        public void SetConcurrency(int concurrency) => Concurrency.SetLimit(concurrency);

        private async Task LoopAsync(Guid sourceId, Func<Guid, IHostWorkItem, Task> processor)
        {
            try
            {
                await foreach (var item in Queue.Reader.ReadAllAsync(_cts.Token))
                {
                    var work = processor(sourceId, item);
                    _inflight[work] = 0;
                    _ = work.ContinueWith(
                        completed => _inflight.TryRemove(completed, out _),
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    if (work.IsCompleted)
                        _inflight.TryRemove(work, out _);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        public async ValueTask DisposeAsync()
        {
            Queue.Writer.TryComplete();
            _cts.Cancel();
            try { await _loop; } catch (OperationCanceledException) { }
            try { await Task.WhenAll(_inflight.Keys); } catch (Exception) { }
            _cts.Dispose();
        }
    }

    internal sealed class ConcurrencyGate
    {
        private readonly object _sync = new();
        private readonly LinkedList<TaskCompletionSource> _waiters = new();
        private int _limit;
        private int _inUse;

        public ConcurrencyGate(int limit) => _limit = Math.Max(1, limit);

        public void SetLimit(int limit)
        {
            lock (_sync)
            {
                _limit = Math.Max(1, limit);
                Pulse();
            }
        }

        public async Task WaitAsync(CancellationToken cancellationToken)
        {
            TaskCompletionSource waiter;
            lock (_sync)
            {
                if (_inUse < _limit)
                {
                    _inUse++;
                    return;
                }

                waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters.AddLast(waiter);
            }

            await using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource)state!).TrySetCanceled(),
                waiter);
            try
            {
                await waiter.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                lock (_sync)
                {
                    // Pulse may drop a cancelled waiter without granting a slot.
                    // Decrement only when this waiter actually received the slot.
                    if (!_waiters.Remove(waiter) && waiter.Task.IsCompletedSuccessfully)
                    {
                        if (_inUse > 0)
                            _inUse--;
                        Pulse();
                    }
                }

                throw;
            }
        }

        public void Release()
        {
            lock (_sync)
            {
                if (_inUse > 0)
                    _inUse--;
                Pulse();
            }
        }

        private void Pulse()
        {
            while (_inUse < _limit && _waiters.First is { } node)
            {
                _waiters.RemoveFirst();
                if (node.Value.TrySetResult())
                    _inUse++;
            }
        }
    }
}
