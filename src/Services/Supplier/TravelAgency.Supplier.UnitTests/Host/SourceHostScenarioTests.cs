using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.UnitTests.Host;

public sealed class SourceHostScenarioTests : IClassFixture<HostTestKit>
{
    private readonly HostTestKit _kit;

    public SourceHostScenarioTests(HostTestKit kit) => _kit = kit;

    [Fact]
    public async Task Tk1_PerMinuteLimit_QueuesExcessCalls()
    {
        await _kit.ResetAsync(perMinuteLimit: 2, dailyBudget: 100);
        var started = 0;
        _kit.Adapter.Reset();

        var tasks = Enumerable.Range(0, 4).Select(async _ =>
        {
            Interlocked.Increment(ref started);
            return await _kit.Host.ExecuteAsync(_kit.SourceId, BudgetShareKind.Visitors, "CheckHealth",
                SourceCapabilities.None, (a, ct) => a.CheckHealthAsync(ct), CancellationToken.None);
        }).ToArray();

        await HostWait.UntilAsync(() => _kit.Adapter.Calls >= 2);
        await Task.Delay(80);
        _kit.Adapter.Calls.Should().Be(2);

        await HostWait.PumpUntilAsync(_kit.Clock, Task.WhenAll(tasks), TimeSpan.FromSeconds(5));
        _kit.Adapter.Calls.Should().Be(4);
        _kit.Adapter.CallTimes.Should().HaveCount(4);
        var firstWindow = _kit.Adapter.CallTimes.Count(t => t < _kit.Adapter.CallTimes[0].AddMinutes(1));
        firstWindow.Should().BeLessThanOrEqualTo(2);
    }

    [Fact]
    public async Task Tk2_BudgetShares_RefuseBackgroundFirst_AndResetAtSourceMidnight()
    {
        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 20);

        for (var i = 0; i < 5; i++)
            await Call(BudgetShareKind.Background);

        var background = async () => await Call(BudgetShareKind.Background);
        await background.Should().ThrowAsync<SourceBudgetExceededException>();

        await Call(BudgetShareKind.Visitors);
        await Call(BudgetShareKind.Actualization);

        for (var i = 0; i < 11; i++)
            await Call(BudgetShareKind.Visitors);
        var visitors = async () => await Call(BudgetShareKind.Visitors);
        await visitors.Should().ThrowAsync<SourceBudgetExceededException>();

        await Call(BudgetShareKind.Actualization);
        await Call(BudgetShareKind.Actualization);
        var actualize = async () => await Call(BudgetShareKind.Actualization);
        await actualize.Should().ThrowAsync<SourceBudgetExceededException>();

        var moscow = TimeZoneInfo.FindSystemTimeZoneById("Europe/Moscow");
        var local = TimeZoneInfo.ConvertTime(_kit.Clock.GetUtcNow(), moscow);
        var nextMidnight = new DateTimeOffset(local.Date.AddDays(1), moscow.GetUtcOffset(local.Date.AddDays(1)));
        _kit.Clock.Advance(nextMidnight - _kit.Clock.GetUtcNow() + TimeSpan.FromMinutes(1));
        await Call(BudgetShareKind.Background);
        var days = await _kit.WithDbAsync(async db =>
            await db.SourceBudgetDays.Where(x => x.SourceId == _kit.SourceId).Select(x => x.Day).Distinct().CountAsync());
        days.Should().Be(2);
    }

    [Fact]
    public async Task Tk3_RetriesOnlyUnavailable_BreakerOpensAndCloses_TimeoutIsThirtySeconds()
    {
        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 200);

        _kit.Adapter.EnqueueFailure(new SourceRateLimitedException("slow down"));
        var rate = async () => await Call(BudgetShareKind.Background);
        await rate.Should().ThrowAsync<SourceRateLimitedException>();
        _kit.Adapter.Calls.Should().Be(1);

        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 200);
        _kit.Adapter.EnqueueFailure(new SourceContractException("bad payload"));
        var contract = async () => await Call(BudgetShareKind.Background);
        await contract.Should().ThrowAsync<SourceContractException>();
        _kit.Adapter.Calls.Should().Be(1);

        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 200);
        for (var failure = 0; failure < 3; failure++)
        {
            _kit.Adapter.EnqueueFailure(new SourceUnavailableException("down"));
            _kit.Adapter.EnqueueFailure(new SourceUnavailableException("down"));
            _kit.Adapter.EnqueueFailure(new SourceUnavailableException("down"));
            _kit.Adapter.EnqueueFailure(new SourceUnavailableException("down"));
            var call = Call(BudgetShareKind.Background);
            await HostWait.PumpUntilAsync(_kit.Clock, call, TimeSpan.FromSeconds(2));
            var unavailable = async () => await call;
            await unavailable.Should().ThrowAsync<SourceUnavailableException>();
        }

        var open = async () => await Call(BudgetShareKind.Background);
        await open.Should().ThrowAsync<SourceCircuitOpenException>();

        _kit.Clock.Advance(TimeSpan.FromMinutes(10));
        await Call(BudgetShareKind.Background);

        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 200);
        _kit.Adapter.EnqueueHang();
        _kit.Adapter.EnqueueHang();
        _kit.Adapter.EnqueueHang();
        _kit.Adapter.EnqueueHang();
        var hanging = Call(BudgetShareKind.Background);
        await HostWait.PumpUntilAsync(_kit.Clock, hanging, TimeSpan.FromSeconds(5));
        var timeout = async () => await hanging;
        await timeout.Should().ThrowAsync<SourceUnavailableException>();
    }

    [Fact]
    public async Task Retry_ConsumesBudgetOnEveryAdapterAttempt()
    {
        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 20);
        _kit.Adapter.EnqueueFailure(new SourceUnavailableException("down"));
        _kit.Adapter.EnqueueFailure(new SourceUnavailableException("down"));
        _kit.Adapter.EnqueueFailure(new SourceUnavailableException("down"));
        _kit.Adapter.EnqueueFailure(new SourceUnavailableException("down"));

        var call = Call(BudgetShareKind.Background);
        await HostWait.PumpUntilAsync(_kit.Clock, call, TimeSpan.FromSeconds(2));
        var failed = async () => await call;
        await failed.Should().ThrowAsync<SourceUnavailableException>();
        _kit.Adapter.Calls.Should().Be(4);

        var used = await _kit.WithDbAsync(async db =>
            await db.SourceBudgetDays
                .Where(x => x.SourceId == _kit.SourceId && x.Share == "background")
                .SumAsync(x => x.Used));
        used.Should().Be(4);
    }

    [Fact]
    public async Task ConcurrentCalls_StayWithinMaxConcurrentSearches()
    {
        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 100, maxConcurrentSearches: 2);
        var holds = Enumerable.Range(0, 4).Select(_ => _kit.Adapter.EnqueueHold()).ToArray();
        var tasks = Enumerable.Range(0, 4).Select(_ => Call(BudgetShareKind.Visitors)).ToArray();

        await HostWait.UntilAsync(() => _kit.Adapter.Calls >= 2);
        await Task.Delay(80);
        _kit.Adapter.Calls.Should().Be(2);

        foreach (var hold in holds)
            hold.TrySetResult();
        await Task.WhenAll(tasks);
        _kit.Adapter.Calls.Should().Be(4);
    }

    [Fact]
    public async Task Reload_DoesNotDisposeConcurrencyWhileCallIsRunning()
    {
        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 100, maxConcurrentSearches: 2);
        var hold = _kit.Adapter.EnqueueHold();
        var call = Call(BudgetShareKind.Visitors);
        await HostWait.UntilAsync(() => _kit.Adapter.Calls >= 1);

        await _kit.WithDbAsync(async db =>
        {
            var source = await db.Sources.SingleAsync(s => s.Id == _kit.SourceId);
            source.MaxConcurrentSearches = 3;
            await db.SaveChangesAsync();
            return 0;
        });
        await _kit.Host.ReloadAsync(CancellationToken.None);

        hold.TrySetResult();
        await call;
        _kit.Adapter.Calls.Should().Be(1);
    }

    [Fact]
    public async Task ParallelStartRun_CreatesSingleRunningRow()
    {
        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 100);
        var hold = _kit.Adapter.EnqueueHold();
        var first = _kit.Host.StartRunAsync(_kit.SourceId, JobKinds.Health, CancellationToken.None);
        var second = _kit.Host.StartRunAsync(_kit.SourceId, JobKinds.Health, CancellationToken.None);
        var ids = await Task.WhenAll(first, second);

        ids[0].Should().Be(ids[1]);
        var running = await _kit.WithDbAsync(async db =>
            await db.Runs.CountAsync(r => r.SourceId == _kit.SourceId && r.JobKind == JobKinds.Health && r.Status == "running"));
        running.Should().Be(1);

        hold.TrySetResult();
        for (var i = 0; i < 50; i++)
        {
            var status = await _kit.WithDbAsync(async db =>
                (await db.Runs.SingleAsync(r => r.Id == ids[0])).Status);
            if (status != "running")
                return;
            await Task.Delay(40);
        }

        throw new TimeoutException("Запуск не завершился.");
    }

    [Fact]
    public async Task CancelledWaiter_KeepsQueueAdmissionUntilWorkLeavesQueue()
    {
        await _kit.ResetAsync(perMinuteLimit: 200, dailyBudget: 200, maxConcurrentSearches: 1);
        var holds = Enumerable.Range(0, 101).Select(_ => _kit.Adapter.EnqueueHold()).ToArray();
        using var cancelled = new CancellationTokenSource();
        var tasks = new Task[100];
        tasks[0] = Call(BudgetShareKind.Visitors);
        for (var i = 1; i < 100; i++)
        {
            var token = i == 50 ? cancelled.Token : CancellationToken.None;
            tasks[i] = _kit.Host.ExecuteAsync(_kit.SourceId, BudgetShareKind.Visitors, "CheckHealth",
                SourceCapabilities.None, (a, ct) => a.CheckHealthAsync(ct), token);
        }

        Task? extra = null;
        try
        {
            await HostWait.UntilAsync(() =>
                _kit.Adapter.Calls >= 1 && ((SourceHost)_kit.Host).PendingForTests(_kit.SourceId) >= 100);
            cancelled.Cancel();
            var cancelledCall = async () => await tasks[50];
            await cancelledCall.Should().ThrowAsync<OperationCanceledException>();

            extra = Call(BudgetShareKind.Visitors);
            await Task.Delay(40);
            ((SourceHost)_kit.Host).PendingForTests(_kit.SourceId).Should().BeLessThanOrEqualTo(100);
        }
        finally
        {
            foreach (var hold in holds)
                hold.TrySetResult();
            var pending = tasks.Where(t => !t.IsCanceled && !t.IsFaulted).ToList();
            if (extra is not null)
                pending.Add(extra);
            try
            {
                await Task.WhenAll(pending);
            }
            catch (SourceQueueFullException)
            {
            }
        }
    }

    [Fact]
    public async Task StaleRunningRow_DoesNotBlockNextStart()
    {
        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 100);
        var staleId = Guid.NewGuid();
        await _kit.WithDbAsync(async db =>
        {
            db.Runs.Add(new SourceRun
            {
                Id = staleId,
                SourceId = _kit.SourceId,
                JobKind = JobKinds.Health,
                StartedAt = _kit.Clock.GetUtcNow(),
                Status = RunStatuses.Running
            });
            await db.SaveChangesAsync();
            return 0;
        });

        var runId = await _kit.Host.StartRunAsync(_kit.SourceId, JobKinds.Health, CancellationToken.None);
        runId.Should().NotBe(staleId);

        for (var i = 0; i < 50; i++)
        {
            var stale = await _kit.WithDbAsync(async db => await db.Runs.SingleAsync(r => r.Id == staleId));
            var current = await _kit.WithDbAsync(async db => await db.Runs.SingleAsync(r => r.Id == runId));
            if (stale.Status != RunStatuses.Running && current.Status != RunStatuses.Running)
            {
                stale.Status.Should().Be(RunStatuses.Failed);
                return;
            }

            await Task.Delay(40);
        }

        throw new TimeoutException("Зависший запуск не был закрыт.");
    }

    [Fact]
    public async Task CrashLeftoverRunningRow_DoesNotSkipExecution()
    {
        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 100);
        var leftoverId = Guid.NewGuid();
        await _kit.WithDbAsync(async db =>
        {
            db.Runs.Add(new SourceRun
            {
                Id = leftoverId,
                SourceId = _kit.SourceId,
                JobKind = JobKinds.Health,
                StartedAt = new DateTimeOffset(2026, 3, 10, 8, 0, 0, TimeSpan.Zero),
                Status = RunStatuses.Running
            });
            await db.SaveChangesAsync();
            return 0;
        });

        var runId = await _kit.Host.StartRunAsync(_kit.SourceId, JobKinds.Health, CancellationToken.None);
        runId.Should().NotBe(leftoverId);

        for (var i = 0; i < 50; i++)
        {
            var leftover = await _kit.WithDbAsync(async db => await db.Runs.SingleAsync(r => r.Id == leftoverId));
            var current = await _kit.WithDbAsync(async db => await db.Runs.SingleAsync(r => r.Id == runId));
            if (leftover.Status != RunStatuses.Running && current.Status != RunStatuses.Running)
            {
                leftover.Status.Should().Be(RunStatuses.Failed);
                current.Status.Should().Be(RunStatuses.Succeeded);
                _kit.Adapter.Calls.Should().BeGreaterThan(0);
                return;
            }

            await Task.Delay(40);
        }

        throw new TimeoutException("Остаток прошлого запуска не был закрыт.");
    }

    [Fact]
    public async Task CatalogRetry_DoesNotFailRunsStartedAfterProcessStart()
    {
        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 100);
        var previousId = Guid.NewGuid();
        var liveId = Guid.NewGuid();
        await _kit.WithDbAsync(async db =>
        {
            db.Runs.Add(new SourceRun
            {
                Id = previousId,
                SourceId = _kit.SourceId,
                JobKind = JobKinds.Health,
                StartedAt = _kit.Clock.GetUtcNow().AddMinutes(-10),
                Status = RunStatuses.Running
            });
            await db.SaveChangesAsync();
            return 0;
        });

        var synchronizer = new SourceCatalogSynchronizer(
            _kit.Services.GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build(),
            _kit.Clock,
            NullLogger<SourceCatalogSynchronizer>.Instance);

        await _kit.WithDbAsync(async db =>
        {
            db.Runs.Add(new SourceRun
            {
                Id = liveId,
                SourceId = _kit.SourceId,
                JobKind = JobKinds.Hotels,
                StartedAt = _kit.Clock.GetUtcNow(),
                Status = RunStatuses.Running
            });
            await db.SaveChangesAsync();
            return 0;
        });

        await synchronizer.StartAsync(CancellationToken.None);

        var previous = await _kit.WithDbAsync(async db => await db.Runs.SingleAsync(r => r.Id == previousId));
        var live = await _kit.WithDbAsync(async db => await db.Runs.SingleAsync(r => r.Id == liveId));
        previous.Status.Should().Be(RunStatuses.Failed);
        live.Status.Should().Be(RunStatuses.Running);
    }

    [Fact]
    public async Task ScheduleUpdate_DoesNotForceImmediateRun()
    {
        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 100);
        await using var scope = _kit.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var store = new SourceAdminStore(
            db,
            _kit.Clock,
            _kit.Services.GetRequiredService<ISourceCredentialReader>());

        await store.UpdateSourceAsync(_kit.SourceId, new UpdateSourceRequest(
            null, null, null, null, null, null, null,
            [new UpdateSourceScheduleRequest(JobKinds.Dictionaries, null, "03:00", true)]), CancellationToken.None);

        var schedule = await db.SourceSchedules.SingleAsync(s => s.SourceId == _kit.SourceId && s.JobKind == JobKinds.Dictionaries);
        schedule.NextRunAt.Should().NotBeNull();
        schedule.NextRunAt!.Value.Should().BeAfter(_kit.Clock.GetUtcNow());
        var moscow = TimeZoneInfo.FindSystemTimeZoneById("Europe/Moscow");
        var local = TimeZoneInfo.ConvertTime(schedule.NextRunAt.Value, moscow);
        local.Hour.Should().Be(3);
        local.Minute.Should().Be(0);
    }

    [Fact]
    public async Task Tk5_CredentialsStayOutOfDatabaseAndErrors()
    {
        await _kit.ResetAsync(perMinuteLimit: 100, dailyBudget: 20);
        await Call(BudgetShareKind.Background);

        var snapshot = await _kit.WithDbAsync(async db =>
        {
            var sources = await db.Sources.ToListAsync();
            var runs = await db.Runs.ToListAsync();
            return string.Join('|', sources.ConvertAll(s => $"{s.Code}{s.Name}{s.AdapterType}"))
                   + string.Join('|', runs.ConvertAll(r => r.ErrorMessage));
        });
        snapshot.Should().NotContain("super-secret-key-445");

        _kit.Adapter.HealthMessage = "источник отклонил ключ super-secret-key-445";
        var runId = await _kit.Host.StartRunAsync(_kit.SourceId, JobKinds.Health, CancellationToken.None);
        string? stored = null;
        for (var i = 0; i < 50; i++)
        {
            stored = await _kit.WithDbAsync(async db =>
                (await db.Runs.SingleAsync(r => r.Id == runId)).ErrorMessage);
            var status = await _kit.WithDbAsync(async db =>
                (await db.Runs.SingleAsync(r => r.Id == runId)).Status);
            if (status != "running")
                break;
            await Task.Delay(40);
        }

        stored.Should().NotBeNull();
        stored.Should().NotContain("super-secret-key-445");
    }

    private Task Call(BudgetShareKind share)
        => _kit.Host.ExecuteAsync(_kit.SourceId, share, "CheckHealth",
            SourceCapabilities.None, (a, ct) => a.CheckHealthAsync(ct), CancellationToken.None);
}
