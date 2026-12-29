using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
// FakeTimeProvider is used by HostWait.PumpUntilAsync.
using Testcontainers.PostgreSql;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Dictionaries;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Application.Matching;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Application.PriceFrom;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.Infrastructure.PriceFrom;
using TravelAgency.Supplier.Infrastructure.References;

namespace TravelAgency.Supplier.UnitTests.Host;

public sealed class HostTestKit : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_supplier_host")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));
    public ControllableAdapter Adapter { get; } = new();
    public ServiceProvider Services { get; private set; } = null!;
    public Guid SourceId { get; } = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");

    public async Task InitializeAsync()
    {
        Adapter.Clock = Clock;
        await _postgres.StartAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<SupplierDbContext>(o => o.UseNpgsql(_postgres.GetConnectionString()));
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<ISourceAdapter>(Adapter);
        services.AddSingleton<ISourceRegistry, SourceRegistry>();
        services.AddSingleton<ISourceCredentialReader>(_ => new SourceCredentialReader(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Sources:fake:ApiKey"] = "super-secret-key-445"
            }).Build()));
        services.AddSingleton<SupplierMetrics>();
        services.Configure<SourceHostOptions>(_ => { });
        services.Configure<HotelMatchOptions>(_ => { });
        services.AddScoped<IReferenceIngestor, ReferenceIngestor>();
        services.AddScoped<IDictionaryStore, DictionaryStore>();
        services.AddScoped<IMappingAdminStore, MappingAdminStore>();
        services.AddSingleton<IPriceFromWriter, PriceFromWriter>();
        services.AddSingleton<IPriceFromCollector, PriceFromCollector>();
        services.AddSingleton<ISourceHost, SourceHost>();
        Services = services.BuildServiceProvider();

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.MigrateAsync();

        db.Sources.Add(new Source
        {
            Id = SourceId,
            Code = "fake",
            Kind = "demo",
            AdapterType = Adapter.AdapterType,
            Name = "Fake",
            Enabled = true,
            Priority = 90,
            PerMinuteLimit = 2,
            MaxConcurrentSearches = 8,
            DailyBudget = 20,
            BudgetShares = """{"visitors":60,"background":25,"actualization":15}""",
            BudgetTimezone = "Europe/Moscow"
        });
        await db.SaveChangesAsync();
        await Services.GetRequiredService<ISourceHost>().ReloadAsync(CancellationToken.None);
    }

    public ISourceHost Host => Services.GetRequiredService<ISourceHost>();

    public async Task ResetAsync(int perMinuteLimit = 2, int dailyBudget = 20, int maxConcurrentSearches = 8)
    {
        Adapter.Reset();
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        db.SourceBudgetDays.RemoveRange(db.SourceBudgetDays);
        db.Runs.RemoveRange(db.Runs);
        var source = await db.Sources.SingleAsync(s => s.Id == SourceId);
        source.Enabled = true;
        source.DisabledUntil = null;
        source.ConsecutiveFailures = 0;
        source.PerMinuteLimit = perMinuteLimit;
        source.MaxConcurrentSearches = maxConcurrentSearches;
        source.DailyBudget = dailyBudget;
        source.BudgetShares = """{"visitors":60,"background":25,"actualization":15}""";
        source.BudgetTimezone = "Europe/Moscow";
        await db.SaveChangesAsync();
        await Host.ReloadAsync(CancellationToken.None);
        ((SourceHost)Host).ResetLimitsForTests();
    }

    public async Task<T> WithDbAsync<T>(Func<SupplierDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await action(db);
    }

    public async Task DisposeAsync()
    {
        if (Services is not null)
            await Services.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

public sealed class ControllableAdapter : ISourceAdapter
{
    private readonly Queue<Func<CancellationToken, Task>> _script = new();
    private readonly object _sync = new();
    private int _calls;
    public int Calls => Volatile.Read(ref _calls);
    public List<DateTimeOffset> CallTimes { get; } = [];
    public TimeProvider? Clock { get; set; }

    public string AdapterType => "fake-contract";
    public SourceCapabilities Capabilities =>
        SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
        | SourceCapabilities.PriceList | SourceCapabilities.Actualize | SourceCapabilities.HotOffers;

    public string? HealthMessage { get; set; }

    public void Reset()
    {
        lock (_sync)
        {
            _calls = 0;
            CallTimes.Clear();
            _script.Clear();
            HealthMessage = null;
        }
    }

    public void EnqueueFailure(Exception error)
    {
        lock (_sync)
            _script.Enqueue(_ => Task.FromException(error));
    }

    public void EnqueueHang()
    {
        lock (_sync)
        {
            _script.Enqueue(async ct =>
            {
                var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                await using var _ = ct.Register(() => hang.TrySetCanceled(ct));
                await hang.Task;
            });
        }
    }

    public TaskCompletionSource EnqueueHold()
    {
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            _script.Enqueue(async ct =>
            {
                await using var _ = ct.Register(() => hold.TrySetCanceled(ct));
                await hold.Task;
            });
        }

        return hold;
    }

    private async Task BeforeCall(CancellationToken ct)
    {
        Func<CancellationToken, Task>? next = null;
        lock (_sync)
        {
            Interlocked.Increment(ref _calls);
            if (Clock is not null)
                CallTimes.Add(Clock.GetUtcNow());
            if (_script.Count > 0)
                next = _script.Dequeue();
        }

        if (next is not null)
            await next(ct);
        ct.ThrowIfCancellationRequested();
    }

    public async Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct)
    {
        await BeforeCall(ct);
        return new DictionaryPage([new DictionaryItem("TR", "Турция", null, new Dictionary<string, string>())], null);
    }

    public async Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
    {
        await BeforeCall(ct);
        return new HotelPage([], null);
    }

    public async Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
    {
        await BeforeCall(ct);
        return new SearchHandle("s", new DateTimeOffset(2026, 3, 10, 9, 0, 0, TimeSpan.Zero));
    }

    public async Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
    {
        await BeforeCall(ct);
        return new SearchPoll(100, true, [], null);
    }

    public async Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
    {
        await BeforeCall(ct);
        return new PriceListPage([], null);
    }

    public async Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
    {
        await BeforeCall(ct);
        return new HotOfferPage([]);
    }

    public async Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
    {
        await BeforeCall(ct);
        return new ActualizeResult(ActualizeStatus.Confirmed, null, [], [], null, null);
    }

    public async Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
    {
        await BeforeCall(ct);
        return HealthMessage is null ? new SourceHealth(true, null) : new SourceHealth(false, HealthMessage);
    }
}

internal static class HostWait
{
    public static async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (condition())
                return;
            await Task.Delay(20);
        }

        throw new TimeoutException("Условие теста не выполнилось.");
    }

    public static async Task PumpUntilAsync(FakeTimeProvider clock, Task task, TimeSpan step)
    {
        for (var i = 0; i < 400 && !task.IsCompleted; i++)
        {
            clock.Advance(step);
            await Task.Delay(15);
        }

        if (!task.IsCompleted)
            throw new TimeoutException("Вызов хоста не завершился после продвижения часов.");
    }
}
