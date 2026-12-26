using Microsoft.EntityFrameworkCore;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Sources;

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
