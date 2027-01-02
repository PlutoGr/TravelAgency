using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.IntegrationTests.Helpers;

namespace TravelAgency.Supplier.IntegrationTests.TourvisorHost;

public sealed class TourvisorHostApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public static readonly DateTimeOffset NoonMoscowUtc = new(2026, 3, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_supplier_tv_host")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public FakeTimeProvider Clock { get; } = new(NoonMoscowUtc);
    public TourvisorIntegrationAdapter Tourvisor { get; } = new();
    public CountingSourceAdapter DemoAggregator { get; private set; } = null!;
    public CountingSourceAdapter DemoPricelist { get; private set; } = null!;
    public Guid TourvisorId { get; private set; }
    public Guid DemoAggregatorId { get; private set; }
    public Guid DemoPricelistId { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(Clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Moscow")).DateTime);

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        using var client = CreateClient();
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.MigrateAsync();
        TourvisorId = (await db.Sources.SingleAsync(s => s.Code == "tourvisor")).Id;
        DemoAggregatorId = (await db.Sources.SingleAsync(s => s.Code == "demo-aggregator")).Id;
        DemoPricelistId = (await db.Sources.SingleAsync(s => s.Code == "demo-pricelist")).Id;
        var registry = Services.GetRequiredService<ISourceRegistry>();
        DemoAggregator = (CountingSourceAdapter)registry.FindAdapter("demo-aggregator")!;
        DemoPricelist = (CountingSourceAdapter)registry.FindAdapter("demo-pricelist")!;
        Tourvisor.Reset(Today);
    }

    public async Task ResetAsync(
        bool tourvisorEnabled = true,
        bool demoEnabled = true,
        int dailyBudget = 3000,
        int visitorUsed = 0)
    {
        Tourvisor.Reset(Today);
        DemoAggregator.ResetCounts();
        DemoPricelist.ResetCounts();
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM search_offers; DELETE FROM search_sessions;");
        db.HotelMappings.RemoveRange(db.HotelMappings);
        db.Hotels.RemoveRange(db.Hotels);
        db.SourceDictionaryMaps.RemoveRange(db.SourceDictionaryMaps);
        db.Resorts.RemoveRange(db.Resorts);
        db.Countries.RemoveRange(db.Countries);
        db.DepartureCities.RemoveRange(db.DepartureCities);
        db.Operators.RemoveRange(db.Operators);
        db.Runs.RemoveRange(db.Runs);
        db.SourceBudgetDays.RemoveRange(db.SourceBudgetDays);
        db.PriceFromSnapshots.RemoveRange(db.PriceFromSnapshots);

        foreach (var source in await db.Sources.ToListAsync())
        {
            source.DisabledUntil = null;
            source.ConsecutiveFailures = 0;
            source.DailyBudget = dailyBudget;
            source.BudgetShares = """{"visitors":60,"background":25,"actualization":15}""";
            source.BudgetTimezone = "Europe/Moscow";
            source.PerMinuteLimit = 10_000;
            if (source.Code == "tourvisor")
                source.Enabled = tourvisorEnabled;
            else
                source.Enabled = demoEnabled;
        }

        if (visitorUsed > 0)
        {
            db.SourceBudgetDays.Add(new SourceBudgetDay
            {
                SourceId = TourvisorId,
                Day = Today,
                Share = BudgetShareNames.Visitors,
                Used = visitorUsed
            });
        }

        await db.SaveChangesAsync();
        await Services.GetRequiredService<TravelAgency.Supplier.Application.Hosting.ISourceHost>()
            .ReloadAsync(CancellationToken.None);
        ((SourceHost)Services.GetRequiredService<TravelAgency.Supplier.Application.Hosting.ISourceHost>())
            .ResetLimitsForTests();

        for (var i = 0; i < 50 && await db.Runs.AnyAsync(r => r.Status == "running"); i++)
            await Task.Delay(50);
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("JwtSettings:SigningKey", JwtTokenHelper.SigningKey);
        builder.UseSetting("ASPNETCORE_RUN_MIGRATIONS", "true");
        builder.UseSetting("ConnectionStrings:SupplierDb", _postgres.GetConnectionString());
        builder.UseSetting("GrpcSettings:InternalServiceToken", "test-internal-token");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:Issuer"] = JwtTokenHelper.Issuer,
                ["JwtSettings:Audience"] = JwtTokenHelper.Audience,
                ["JwtSettings:SigningKey"] = JwtTokenHelper.SigningKey,
                ["JwtSettings:AccessTokenExpirationMinutes"] = "15",
                ["JwtSettings:ValidateLifetime"] = "true",
                ["ConnectionStrings:SupplierDb"] = _postgres.GetConnectionString(),
                ["GrpcSettings:InternalServiceToken"] = "test-internal-token",
                ["ASPNETCORE_RUN_MIGRATIONS"] = "true",
                ["SupplierHost:MaxRetries"] = "3",
                ["SupplierSearch:PollIntervalMs"] = "20",
                ["SupplierSearch:PageSize"] = "2",
                ["SupplierSearch:SessionMinutes"] = "15",
                ["Sources:demo-aggregator:Enabled"] = "true",
                ["Sources:demo-aggregator:AdapterType"] = "demo-aggregator",
                ["Sources:demo-aggregator:Seed"] = "446",
                ["Sources:demo-aggregator:ResponseLatencyMs"] = "0",
                ["Sources:demo-aggregator:ErrorShare"] = "0",
                ["Sources:demo-pricelist:Enabled"] = "true",
                ["Sources:demo-pricelist:AdapterType"] = "demo-pricelist",
                ["Sources:demo-pricelist:Seed"] = "451",
                ["Sources:demo-pricelist:ResponseLatencyMs"] = "0",
                ["Sources:demo-pricelist:ErrorShare"] = "0",
                ["Sources:tourvisor:Enabled"] = "false",
                ["Sources:tourvisor:AdapterType"] = "tourvisor",
                ["Sources:tourvisor:Kind"] = "aggregator",
                ["Sources:tourvisor:Name"] = "Tourvisor",
                ["Sources:tourvisor:Priority"] = "40",
                ["Sources:tourvisor:DailyBudget"] = "3000"
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            WrapDemoAdapters(services);
            services.AddSingleton<ISourceAdapter>(Tourvisor);

            services.RemoveAll<DbContextOptions<SupplierDbContext>>();
            services.RemoveAll<SupplierDbContext>();
            services.AddDbContext<SupplierDbContext>(options => options.UseNpgsql(_postgres.GetConnectionString()));

            foreach (var hosted in services.Where(d => d.ImplementationType == typeof(SourceSchedulerWorker)).ToList())
                services.Remove(hosted);

            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = JwtTokenHelper.Issuer,
                    ValidAudience = JwtTokenHelper.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtTokenHelper.SigningKey)),
                    ClockSkew = TimeSpan.Zero,
                    RoleClaimType = System.Security.Claims.ClaimTypes.Role
                };
            });
        });
    }

    private static void WrapDemoAdapters(IServiceCollection services)
    {
        var descriptors = services.Where(d => d.ServiceType == typeof(ISourceAdapter)).ToList();
        foreach (var descriptor in descriptors)
            services.Remove(descriptor);

        foreach (var descriptor in descriptors)
        {
            services.AddSingleton<ISourceAdapter>(sp =>
            {
                var inner = descriptor.ImplementationInstance as ISourceAdapter
                    ?? descriptor.ImplementationFactory?.Invoke(sp) as ISourceAdapter
                    ?? throw new InvalidOperationException("Переходник источника не зарегистрирован.");
                return inner.AdapterType.StartsWith("demo-", StringComparison.OrdinalIgnoreCase)
                    ? new CountingSourceAdapter(inner)
                    : inner;
            });
        }
    }
}

public sealed class TourvisorIntegrationAdapter : ISourceAdapter
{
    public string AdapterType => "tourvisor";
    public SourceCapabilities Capabilities { get; set; } =
        SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
        | SourceCapabilities.Actualize | SourceCapabilities.HotelDetails | SourceCapabilities.TourDetails;

    public int StartSearchCalls;
    public int PollSearchCalls;
    public int ActualizeCalls;
    public int HttpCalls;
    public int SearchStarts;
    public int ContinueCalls;
    public int EstimateStarts { get; set; } = 1;
    public int HttpPerPoll { get; set; } = 2;
    public bool FailFirstStart { get; set; }
    public bool FailFirstActualize { get; set; }
    public bool HoldAfterFirstStart { get; set; }
    public TaskCompletionSource? StartHold { get; set; }
    public bool AccumulateOffers { get; set; } = true;
    public int PauseBeforePoll { get; set; }
    private TaskCompletionSource _pollRelease = NewRelease();

    public List<DictionaryItem> Countries { get; set; } = [];
    public List<DictionaryItem> Resorts { get; set; } = [];
    public List<DictionaryItem> DepartureCities { get; set; } = [];
    public List<DictionaryItem> Meals { get; set; } = [];
    public List<DictionaryItem> Operators { get; set; } = [];
    public List<SourceHotel> Hotels { get; set; } = [];
    public List<IReadOnlyList<SourceOffer>> PollScript { get; set; } = [];

    private readonly Dictionary<string, int> _polls = new(StringComparer.Ordinal);
    private DateOnly _today;
    private int _startFailuresLeft;
    private int _actualizeFailuresLeft;

    public void Reset(DateOnly today)
    {
        _today = today;
        StartSearchCalls = 0;
        PollSearchCalls = 0;
        ActualizeCalls = 0;
        HttpCalls = 0;
        SearchStarts = 0;
        ContinueCalls = 0;
        EstimateStarts = 1;
        HttpPerPoll = 2;
        FailFirstStart = false;
        FailFirstActualize = false;
        HoldAfterFirstStart = false;
        StartHold = null;
        AccumulateOffers = true;
        PauseBeforePoll = 0;
        _pollRelease.TrySetResult();
        _pollRelease = NewRelease();
        _polls.Clear();
        _startFailuresLeft = 0;
        _actualizeFailuresLeft = 0;
        Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
            | SourceCapabilities.Actualize | SourceCapabilities.HotelDetails | SourceCapabilities.TourDetails;
        Countries = [Item("TR", "Турция")];
        Resorts = [new DictionaryItem("TR1", "Анталья", "TR", Empty())];
        DepartureCities = [Item("MOW", "Москва")];
        Meals = [Item("AI", "Все включено")];
        Operators = [Item("OP1", "Оператор Альфа")];
        Hotels = [new SourceHotel("H001", "Отель TR 1", "TR", "TR1", 5, 36.80, 30.70)];
        PollScript =
        [
            [Offer("A", 80_000, "ref-a"), Offer("B", 70_000, "ref-b")],
            [Offer("A", 80_000, "ref-a"), Offer("B", 70_000, "ref-b")],
            [Offer("A", 80_000, "ref-a"), Offer("B", 65_000, "ref-b"), Offer("C", 60_000, "ref-c")],
            []
        ];
    }

    public int EstimateSearchStarts(SourceSearchQuery query) => Math.Max(1, EstimateStarts);

    public async Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct)
    {
        await HttpAsync(SourceHttpGroup.Reference, ct);
        IReadOnlyList<DictionaryItem> items = kind switch
        {
            DictionaryKind.Countries => Countries,
            DictionaryKind.Resorts => Resorts,
            DictionaryKind.DepartureCities => DepartureCities,
            DictionaryKind.Meals => Meals,
            DictionaryKind.Operators => Operators,
            _ => []
        };
        return new DictionaryPage(items, null);
    }

    public async Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
    {
        await HttpAsync(SourceHttpGroup.Reference, ct);
        return new HotelPage(Hotels, null);
    }

    public async Task<HotelDetails> GetHotelDetailsAsync(string hotelCode, CancellationToken ct)
    {
        await HttpAsync(SourceHttpGroup.Reference, ct);
        if (string.IsNullOrWhiteSpace(hotelCode))
            throw new SourceContractException("Код отеля пуст.");
        return new HotelDetails(hotelCode, "Описание", 36.8, 30.7, [new HotelRoomType("STD", "Стандарт")],
            ["https://source.example/h.jpg"]);
    }

    public async Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
    {
        Interlocked.Increment(ref StartSearchCalls);
        var starts = EstimateSearchStarts(query);
        if (FailFirstStart)
        {
            FailFirstStart = false;
            _startFailuresLeft = 1;
        }

        for (var i = 0; i < starts; i++)
        {
            await HttpAsync(SourceHttpGroup.Search, ct);
            SourceCallScope.ReportSearchStart();
            Interlocked.Increment(ref SearchStarts);
            if (HoldAfterFirstStart && i == 0 && StartHold is not null)
                await StartHold.Task.WaitAsync(ct);
        }

        if (_startFailuresLeft > 0)
        {
            _startFailuresLeft--;
            throw new SourceUnavailableException("старт недоступен");
        }

        var id = "tv-" + Guid.NewGuid().ToString("N");
        lock (_polls)
            _polls[id] = 0;
        return new SearchHandle(id, TourvisorHostApiFactory.NoonMoscowUtc);
    }

    public async Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
    {
        Interlocked.Increment(ref PollSearchCalls);
        int poll;
        lock (_polls)
        {
            _polls.TryGetValue(handle.SourceSearchId, out poll);
            poll++;
            _polls[handle.SourceSearchId] = poll;
        }

        if (PauseBeforePoll > 0 && poll >= PauseBeforePoll)
            await _pollRelease.Task.WaitAsync(ct);

        for (var i = 0; i < Math.Max(1, HttpPerPoll); i++)
            await HttpAsync(SourceHttpGroup.Search, ct);

        var index = Math.Min(poll - 1, Math.Max(0, PollScript.Count - 1));
        IReadOnlyList<SourceOffer> offers;
        if (AccumulateOffers)
        {
            offers = PollScript.Take(poll).SelectMany(x => x)
                .GroupBy(o => o.SourceOfferRef)
                .Select(g => g.Last())
                .ToList();
        }
        else
        {
            offers = index < PollScript.Count ? PollScript[index] : [];
        }

        var completed = poll >= PollScript.Count;
        return new SearchPoll(completed ? 100 : poll * 25, completed, offers, completed ? null : poll.ToString());
    }

    public async Task<SearchHandle> ContinueSearchAsync(SearchHandle handle, CancellationToken ct)
    {
        Interlocked.Increment(ref ContinueCalls);
        await HttpAsync(SourceHttpGroup.Search, ct);
        SourceCallScope.ReportSearchContinue();
        return handle;
    }

    public Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
        => throw new NotSupportedException();

    public async Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
    {
        Interlocked.Increment(ref ActualizeCalls);
        await HttpAsync(SourceHttpGroup.Search, ct);
        SourceCallScope.ReportSearchStart();
        if (FailFirstActualize)
        {
            FailFirstActualize = false;
            _actualizeFailuresLeft = 1;
        }
        if (_actualizeFailuresLeft > 0)
        {
            _actualizeFailuresLeft--;
            throw new SourceUnavailableException("актуализация недоступна");
        }

        var found = Offer("A", 80_000, offer.Value);
        return new ActualizeResult(ActualizeStatus.Confirmed, found, [], [], found.Price, "RUB");
    }

    public async Task<TourDetails> GetTourAsync(SourceOfferRef tourRef, CancellationToken ct)
    {
        await HttpAsync(SourceHttpGroup.Search, ct);
        return new TourDetails(tourRef.Value, Offer("A", 80_000, tourRef.Value), "тур");
    }

    public async Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
    {
        await HttpAsync(SourceHttpGroup.Reference, ct);
        return new SourceHealth(true, null);
    }

    public void ReleasePolls()
    {
        var current = _pollRelease;
        _pollRelease = NewRelease();
        current.TrySetResult();
    }

    public void HoldFromPoll(int poll) => PauseBeforePoll = poll;

    private static TaskCompletionSource NewRelease() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SourceOffer Offer(string room, decimal price, string offerRef, int nights = 7)
        => new(
            offerRef, "OP1", "H001", "MOW", _today.AddDays(14), nights, 2, [],
            room, room, "2ADL", "AI", true, price, "RUB", price,
            Availability.Available, Availability.Available, Availability.Available, true,
            "https://operator.example/tour/" + offerRef);

    private async Task HttpAsync(SourceHttpGroup group, CancellationToken ct)
    {
        await SourceCallScope.AccountHttpAsync(group, ct);
        Interlocked.Increment(ref HttpCalls);
        ct.ThrowIfCancellationRequested();
    }

    private static DictionaryItem Item(string code, string name) => new(code, name, null, Empty());
    private static IReadOnlyDictionary<string, string> Empty() => new Dictionary<string, string>();
}
