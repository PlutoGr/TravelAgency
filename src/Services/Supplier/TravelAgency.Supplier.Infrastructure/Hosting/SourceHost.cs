using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.Hosting;

public sealed class SourceHost : ISourceHost, IAsyncDisposable
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ISourceRegistry _registry;
    private readonly ISourceCredentialReader _credentials;
    private readonly SupplierMetrics _metrics;
    private readonly TimeProvider _clock;
    private readonly SourceHostOptions _options;
    private readonly ILogger<SourceHost> _logger;
    private readonly ConcurrentDictionary<Guid, SourceRuntime> _runtimes = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _budgetLocks = new();
    private static readonly AsyncLocal<RequestCounter?> RunRequestCounter = new();

    public SourceHost(
        IServiceScopeFactory scopes,
        ISourceRegistry registry,
        ISourceCredentialReader credentials,
        SupplierMetrics metrics,
        TimeProvider clock,
        IOptions<SourceHostOptions> options,
        ILogger<SourceHost> logger)
    {
        _scopes = scopes;
        _registry = registry;
        _credentials = credentials;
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
            runtime.ResetLimits();
        }
    }

    public async Task<T> ExecuteAsync<T>(
        Guid sourceId,
        BudgetShareKind share,
        string method,
        SourceCapabilities requiredCapability,
        Func<ISourceAdapter, CancellationToken, Task<T>> call,
        CancellationToken cancellationToken)
    {
        var source = await LoadSourceAsync(sourceId, cancellationToken);
        EnsureCallable(source);

        var adapter = _registry.FindAdapter(source.AdapterType)
            ?? throw new SourceContractException($"Переходник {source.AdapterType} не зарегистрирован.");

        if (requiredCapability != SourceCapabilities.None && !adapter.Capabilities.HasFlag(requiredCapability))
            throw new NotSupportedException($"Источник {source.Code} не умеет {requiredCapability}.");

        var runtime = GetOrCreateRuntime(source);
        var work = new HostWorkItem<T>(share, method, call, cancellationToken);
        if (!runtime.Queue.Writer.TryWrite(work))
            throw new SourceQueueFullException("Очередь источника переполнена.", _options.QueueRetryAfterSeconds);

        return await work.Completion.Task.WaitAsync(cancellationToken);
    }

    public async Task<Guid> StartRunAsync(Guid sourceId, string jobKind, CancellationToken cancellationToken)
    {
        if (!JobKinds.IsKnown(jobKind))
            throw new AppValidationException("Неизвестный вид задачи.");

        var source = await LoadSourceAsync(sourceId, cancellationToken);
        var runId = Guid.NewGuid();
        await using (var scope = _scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            db.Runs.Add(new SourceRun
            {
                Id = runId,
                SourceId = source.Id,
                JobKind = jobKind,
                StartedAt = _clock.GetUtcNow(),
                Status = RunStatuses.Running
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        var counter = new RequestCounter();
        _ = Task.Run(() => ExecuteRunAsync(runId, source.Id, jobKind, counter), CancellationToken.None);
        return runId;
    }

    internal async Task ExecuteRunAsync(Guid runId, Guid sourceId, string jobKind, RequestCounter counter)
    {
        RunRequestCounter.Value = counter;
        var itemsIn = 0;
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
                    foreach (var kind in Enum.GetValues<DictionaryKind>())
                    {
                        string? cursor = null;
                        do
                        {
                            var page = await ExecuteAsync(sourceId, BudgetShareKind.Background, "GetDictionary",
                                SourceCapabilities.Dictionaries, (a, ct) => a.GetDictionaryAsync(kind, cursor, ct), CancellationToken.None);
                            requests++;
                            itemsIn += page.Items.Count;
                            cursor = page.NextCursor;
                        } while (!string.IsNullOrEmpty(cursor));
                    }
                    break;
                case JobKinds.Hotels:
                    EnsureCapability(adapter, SourceCapabilities.Hotels);
                    {
                        string? cursor = null;
                        do
                        {
                            var page = await ExecuteAsync(sourceId, BudgetShareKind.Background, "GetHotels",
                                SourceCapabilities.Hotels, (a, ct) => a.GetHotelsAsync(null, cursor, ct), CancellationToken.None);
                            requests++;
                            itemsIn += page.Items.Count;
                            cursor = page.NextCursor;
                        } while (!string.IsNullOrEmpty(cursor));
                    }
                    break;
                case JobKinds.PriceFrom:
                    if (adapter.Capabilities.HasFlag(SourceCapabilities.PriceList))
                    {
                        var today = BudgetCalendar.LocalDay(_clock, source.BudgetTimezone);
                        var page = await ExecuteAsync(sourceId, BudgetShareKind.Background, "GetPriceList",
                            SourceCapabilities.PriceList,
                            (a, ct) => a.GetPriceListAsync(new PriceListScope("MOW", "TR", today, today.AddDays(14)), null, ct),
                            CancellationToken.None);
                        requests++;
                        itemsIn = page.Offers.Count;
                    }
                    else if (adapter.Capabilities.HasFlag(SourceCapabilities.OnlineSearch))
                    {
                        requests += await RunSearchSnapshotAsync(source, adapter);
                    }
                    break;
                case JobKinds.HotOffers:
                    EnsureCapability(adapter, SourceCapabilities.HotOffers);
                    var hot = await ExecuteAsync(sourceId, BudgetShareKind.Background, "GetHotOffers",
                        SourceCapabilities.HotOffers,
                        (a, ct) => a.GetHotOffersAsync(new HotOfferScope("MOW", null), ct),
                        CancellationToken.None);
                    requests++;
                    itemsIn = hot.Offers.Count;
                    break;
            }
        }
        catch (Exception ex)
        {
            status = RunStatuses.Failed;
            errorKind = Classify(ex);
            errorMessage = await SanitizeForSourceAsync(sourceId, ex.Message);
            _logger.LogWarning("Запуск {RunId} источника {SourceId} завершился ошибкой {ErrorKind}", runId, sourceId, errorKind);
        }

        await using var finish = _scopes.CreateAsyncScope();
        var finishDb = finish.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var run = await finishDb.Runs.FirstAsync(r => r.Id == runId);
        run.FinishedAt = _clock.GetUtcNow();
        run.Status = status;
        run.ItemsIn = itemsIn;
        run.RequestsUsed = Math.Max(requests, counter.Value);
        run.ErrorKind = errorKind;
        run.ErrorMessage = Truncate(errorMessage, 1000);
        await finishDb.SaveChangesAsync();
    }

    private async Task<int> RunSearchSnapshotAsync(Source source, ISourceAdapter adapter)
    {
        var today = BudgetCalendar.LocalDay(_clock, source.BudgetTimezone);
        var query = new SourceSearchQuery("MOW", "TR", [], [], today.AddDays(14), today.AddDays(21),
            7, 7, 2, [], [], null);
        var handle = await ExecuteAsync(source.Id, BudgetShareKind.Background, "StartSearch",
            SourceCapabilities.OnlineSearch, (a, ct) => a.StartSearchAsync(query, ct), CancellationToken.None);
        var requests = 1;
        var deadline = _clock.GetUtcNow().AddSeconds(_options.SearchTimeoutSeconds);
        while (_clock.GetUtcNow() < deadline)
        {
            var poll = await ExecuteAsync(source.Id, BudgetShareKind.Background, "PollSearch",
                SourceCapabilities.OnlineSearch, (a, ct) => a.PollSearchAsync(handle, ct), CancellationToken.None);
            requests++;
            if (poll.Completed)
                break;
            await Task.Delay(TimeSpan.FromSeconds(2), _clock, CancellationToken.None);
        }

        return requests;
    }

    private SourceRuntime GetOrCreateRuntime(Source source)
        => _runtimes.GetOrAdd(source.Id, _ => new SourceRuntime(source.Id, _options.QueueCapacity, ProcessAsync));

    private async Task ProcessAsync(Guid sourceId, IHostWorkItem item)
    {
        try
        {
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
        EnsureCallable(source);
        var runtime = GetOrCreateRuntime(source);
        var adapter = _registry.FindAdapter(source.AdapterType)
            ?? throw new SourceContractException($"Переходник {source.AdapterType} не зарегистрирован.");

        await runtime.Concurrency.WaitAsync(item.CancellationToken);
        try
        {
            var delays = _options.RetryDelaysSeconds;
            var maxAttempts = 1 + Math.Min(_options.MaxRetries, delays.Length);
            Exception? last = null;

            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                source = await LoadSourceAsync(sourceId, item.CancellationToken);
                EnsureCallable(source);
                await WaitForRateSlotAsync(runtime, source, item.CancellationToken);
                await ConsumeBudgetAsync(source, item.Share, item.CancellationToken);
                RunRequestCounter.Value?.Increment();

                var started = Stopwatch.GetTimestamp();
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(_options.AdapterTimeoutSeconds), _clock);
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(item.CancellationToken, timeout.Token);
                    var value = await item.InvokeAsync(adapter, linked.Token);
                    var latency = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    _metrics.RecordRequest(source.Code, item.Method, "ok", latency);
                    _logger.LogInformation(
                        "Вызов переходника {Source} {Method} {DurationMs} {Outcome} бюджет {Share}",
                        source.Code, item.Method, (int)latency, "ok", item.Share.ToStoreName());
                    await ResetFailuresAsync(source.Id);
                    return value;
                }
                catch (OperationCanceledException) when (!item.CancellationToken.IsCancellationRequested)
                {
                    last = new SourceUnavailableException("Таймаут вызова переходника.");
                    RecordFailure(source, item, started, "timeout");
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

                if (attempt < maxAttempts)
                    await Task.Delay(TimeSpan.FromSeconds(delays[attempt - 1]), _clock, item.CancellationToken);
            }

            await RegisterFailureAsync(source.Id);
            throw last ?? new SourceUnavailableException("Источник недоступен.");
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

            if (share == BudgetShareKind.Visitors
                && BudgetCalendar.IsAfterReleaseHour(_clock, fresh.BudgetTimezone, _options.BackgroundShareReleaseHour))
            {
                var backgroundUsed = await ReadUsedAsync(db, fresh.Id, day, BudgetShareNames.Background, ct);
                var backgroundLimit = shares.LimitOf(BudgetShareNames.Background, fresh.DailyBudget);
                limit += Math.Max(0, backgroundLimit - backgroundUsed);
            }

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
    {
        if (limit <= 0)
            return false;

        var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO source_budget_days (source_id, day, share, used)
            VALUES ({sourceId}, {day}, {share}, 1)
            ON CONFLICT (source_id, day, share)
            DO UPDATE SET used = source_budget_days.used + 1
            WHERE source_budget_days.used < {limit}
            """, ct);
        return updated > 0;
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

    private async Task ResetFailuresAsync(Guid sourceId)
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

    private async Task<Source> LoadSourceAsync(Guid sourceId, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.Sources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sourceId, ct)
            ?? throw new NotFoundException("Источник не найден.");
    }

    private void EnsureCallable(Source source)
    {
        if (!source.Enabled)
            throw new AppValidationException("Источник выключен.");
        if (source.DisabledUntil is { } until && until > _clock.GetUtcNow())
            throw new SourceCircuitOpenException("Источник временно отключён.");
    }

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
        SourceUnavailableException => SourceErrorKinds.Unavailable,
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
        Task<object?> InvokeAsync(ISourceAdapter adapter, CancellationToken ct);
        void SetResult(object? value);
        void SetException(Exception ex);
    }

    private sealed class HostWorkItem<T>(
        BudgetShareKind share,
        string method,
        Func<ISourceAdapter, CancellationToken, Task<T>> call,
        CancellationToken cancellationToken) : IHostWorkItem
    {
        public BudgetShareKind Share { get; } = share;
        public string Method { get; } = method;
        public CancellationToken CancellationToken { get; } = cancellationToken;
        public TaskCompletionSource<T> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<object?> InvokeAsync(ISourceAdapter adapter, CancellationToken ct)
            => await call(adapter, ct);

        public void SetResult(object? value) => Completion.TrySetResult((T)value!);
        public void SetException(Exception ex) => Completion.TrySetException(ex);
    }

    private sealed class SourceRuntime : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;

        public Channel<IHostWorkItem> Queue { get; }
        public SemaphoreSlim Concurrency { get; }
        public List<DateTimeOffset> Window { get; } = [];
        public object RateLock { get; } = new();
        public DateTimeOffset? PausedUntil { get; set; }

        public void ResetLimits()
        {
            lock (RateLock)
            {
                Window.Clear();
                PausedUntil = null;
            }
        }

        public SourceRuntime(Guid sourceId, int capacity, Func<Guid, IHostWorkItem, Task> processor)
        {
            Queue = Channel.CreateBounded<IHostWorkItem>(new BoundedChannelOptions(Math.Max(1, capacity))
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true,
                SingleWriter = false
            });
            Concurrency = new SemaphoreSlim(8, 8);
            _loop = Task.Run(() => LoopAsync(sourceId, processor));
        }

        private async Task LoopAsync(Guid sourceId, Func<Guid, IHostWorkItem, Task> processor)
        {
            try
            {
                await foreach (var item in Queue.Reader.ReadAllAsync(_cts.Token))
                    _ = processor(sourceId, item);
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
            _cts.Dispose();
            Concurrency.Dispose();
        }
    }
}
