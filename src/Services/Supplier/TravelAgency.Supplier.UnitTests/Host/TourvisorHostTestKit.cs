using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Testcontainers.PostgreSql;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Dictionaries;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Application.Hotels;
using TravelAgency.Supplier.Application.Matching;
using TravelAgency.Supplier.Application.PriceFrom;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Hotels;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.Infrastructure.PriceFrom;
using TravelAgency.Supplier.Infrastructure.References;

namespace TravelAgency.Supplier.UnitTests.Host;

public sealed class TourvisorHostTestKit : IAsyncLifetime
{
    public static readonly DateTimeOffset NoonMoscowUtc = new(2026, 3, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_supplier_tourvisor_host")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public FakeTimeProvider Clock { get; } = new(NoonMoscowUtc);
    public TourvisorProbeAdapter Tourvisor { get; } = new();
    public ControllableAdapter Demo { get; } = new();
    public ServiceProvider Services { get; private set; } = null!;
    public Guid TourvisorId { get; } = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    public Guid DemoId { get; } = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");

    public async Task InitializeAsync()
    {
        Demo.Clock = Clock;
        await _postgres.StartAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<SupplierDbContext>(o => o.UseNpgsql(_postgres.GetConnectionString()));
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<ISourceAdapter>(Tourvisor);
        services.AddSingleton<ISourceAdapter>(Demo);
        services.AddSingleton<ISourceRegistry, SourceRegistry>();
        services.AddSingleton<ISourceCredentialReader>(_ => new SourceCredentialReader(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build()));
        services.AddSingleton<SupplierMetrics>();
        services.Configure<SourceHostOptions>(o => o.MaxRetries = 0);
        services.Configure<HotelMatchOptions>(_ => { });
        services.AddScoped<IReferenceIngestor, ReferenceIngestor>();
        services.AddScoped<IDictionaryStore, DictionaryStore>();
        services.AddScoped<IMappingAdminStore, MappingAdminStore>();
        services.AddSingleton<IPriceFromWriter, PriceFromWriter>();
        services.AddSingleton<IPriceFromCollector, PriceFromCollector>();
        services.AddSingleton<IHotelDetailsStore, HotelDetailsStore>();
        services.AddSingleton<ISourceHost, SourceHost>();
        Services = services.BuildServiceProvider();

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.MigrateAsync();

        db.Sources.Add(new Source
        {
            Id = TourvisorId,
            Code = "tourvisor",
            Kind = "aggregator",
            AdapterType = "tourvisor",
            Name = "Tourvisor",
            Enabled = true,
            Priority = 50,
            PerMinuteLimit = 60,
            MaxConcurrentSearches = 8,
            DailyBudget = 3000,
            BudgetShares = """{"visitors":60,"background":25,"actualization":15}""",
            BudgetTimezone = "Europe/Moscow"
        });
        db.Sources.Add(new Source
        {
            Id = DemoId,
            Code = "demo-aggregator",
            Kind = "aggregator",
            AdapterType = Demo.AdapterType,
            Name = "Демо",
            Enabled = true,
            Priority = 50,
            PerMinuteLimit = 2,
            MaxConcurrentSearches = 8,
            DailyBudget = 3000,
            BudgetShares = """{"visitors":60,"background":25,"actualization":15}""",
            BudgetTimezone = "Europe/Moscow"
        });
        await db.SaveChangesAsync();
        await Services.GetRequiredService<ISourceHost>().ReloadAsync(CancellationToken.None);
    }

    public ISourceHost Host => Services.GetRequiredService<ISourceHost>();

    public async Task ResetAsync()
    {
        Tourvisor.Reset();
        Demo.Reset();
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        db.SourceBudgetDays.RemoveRange(db.SourceBudgetDays);
        db.Runs.RemoveRange(db.Runs);
        var tourvisor = await db.Sources.SingleAsync(s => s.Id == TourvisorId);
        tourvisor.Enabled = true;
        tourvisor.DisabledUntil = null;
        tourvisor.ConsecutiveFailures = 0;
        tourvisor.DailyBudget = 3000;
        tourvisor.PerMinuteLimit = 60;
        var demo = await db.Sources.SingleAsync(s => s.Id == DemoId);
        demo.Enabled = true;
        demo.DisabledUntil = null;
        demo.ConsecutiveFailures = 0;
        demo.PerMinuteLimit = 2;
        demo.DailyBudget = 3000;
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

public sealed class TourvisorProbeAdapter : ISourceAdapter
{
    public string AdapterType => "tourvisor";
    public SourceCapabilities Capabilities =>
        SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
        | SourceCapabilities.Actualize | SourceCapabilities.HotelDetails | SourceCapabilities.TourDetails;

    public int HttpCalls;
    public int SearchStarts;
    public int Continues;
    public int AdapterCalls;
    public int EstimateStarts { get; set; } = 1;
    public int? ActualStarts { get; set; }
    public int HttpPerCall { get; set; } = 1;
    public SourceHttpGroup DefaultGroup { get; set; } = SourceHttpGroup.Search;
    public bool FailNextStart { get; set; }

    public void Reset()
    {
        HttpCalls = 0;
        SearchStarts = 0;
        Continues = 0;
        AdapterCalls = 0;
        EstimateStarts = 1;
        ActualStarts = null;
        HttpPerCall = 1;
        DefaultGroup = SourceHttpGroup.Search;
        FailNextStart = false;
    }

    public int EstimateSearchStarts(SourceSearchQuery query) => Math.Max(1, EstimateStarts);

    public async Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct)
    {
        await AccountAsync(SourceHttpGroup.Reference, ct);
        return new DictionaryPage([new DictionaryItem("TR", "Турция", null, new Dictionary<string, string>())], null);
    }

    public async Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
    {
        await AccountAsync(SourceHttpGroup.Reference, ct);
        return new HotelPage([new SourceHotel("H1", "Отель", "TR", "ANT", 5, 36.8, 30.7)], null);
    }

    public async Task<HotelDetails> GetHotelDetailsAsync(string hotelCode, CancellationToken ct)
    {
        await AccountAsync(SourceHttpGroup.Reference, ct);
        if (string.IsNullOrWhiteSpace(hotelCode))
            throw new SourceContractException("Код отеля пуст.");
        return new HotelDetails(hotelCode, "Описание", 36.8, 30.7, [new HotelRoomType("STD", "Стандарт")], ["https://src.example/1.jpg"]);
    }

    public async Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
    {
        var starts = Math.Max(1, ActualStarts ?? EstimateSearchStarts(query));
        for (var i = 0; i < starts; i++)
        {
            await AccountAsync(SourceHttpGroup.Search, ct);
            SourceCallScope.ReportSearchStart();
            Interlocked.Increment(ref SearchStarts);
        }

        if (FailNextStart)
        {
            FailNextStart = false;
            throw new SourceUnavailableException("старт недоступен");
        }

        return new SearchHandle("tv-search", TourvisorHostTestKit.NoonMoscowUtc);
    }

    public async Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
    {
        var requests = Math.Max(1, HttpPerCall);
        for (var i = 0; i < requests; i++)
            await AccountAsync(SourceHttpGroup.Search, ct);
        return new SearchPoll(100, true, [], null);
    }

    public async Task<SearchHandle> ContinueSearchAsync(SearchHandle handle, CancellationToken ct)
    {
        await AccountAsync(SourceHttpGroup.Search, ct);
        SourceCallScope.ReportSearchContinue();
        Interlocked.Increment(ref Continues);
        return handle;
    }

    public Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
        => throw new NotSupportedException();

    public async Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
    {
        await AccountAsync(SourceHttpGroup.Search, ct);
        SourceCallScope.ReportSearchStart();
        return new ActualizeResult(ActualizeStatus.Confirmed, null, [], [], null, null);
    }

    public async Task<TourDetails> GetTourAsync(SourceOfferRef tourRef, CancellationToken ct)
    {
        await AccountAsync(SourceHttpGroup.Search, ct);
        return new TourDetails(tourRef.Value, null, "тур");
    }

    public async Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
    {
        await AccountAsync(SourceHttpGroup.Reference, ct);
        return new SourceHealth(true, null);
    }

    private async Task AccountAsync(SourceHttpGroup group, CancellationToken ct)
    {
        Interlocked.Increment(ref AdapterCalls);
        await SourceCallScope.AccountHttpAsync(group, ct);
        Interlocked.Increment(ref HttpCalls);
        ct.ThrowIfCancellationRequested();
    }
}
