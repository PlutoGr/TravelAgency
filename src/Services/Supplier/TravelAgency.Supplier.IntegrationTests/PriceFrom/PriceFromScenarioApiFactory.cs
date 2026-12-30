using System.Collections.Concurrent;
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
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.IntegrationTests.Helpers;

namespace TravelAgency.Supplier.IntegrationTests.PriceFrom;

public sealed class PriceFromScenarioApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_supplier_price_from")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));
    public PriceFromScenarioAdapter Adapter { get; } = new();
    public Guid SourceId { get; private set; }
    public Guid SecondSourceId { get; private set; }

    public DateOnly Today => DateOnly.FromDateTime(Clock.GetUtcNow().UtcDateTime);

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        using var client = CreateClient();
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.MigrateAsync();
        var source = await db.Sources.SingleAsync(s => s.Code == "scenario");
        source.AdapterType = Adapter.AdapterType;
        source.Enabled = true;
        source.PerMinuteLimit = 10_000;
        source.DailyBudget = 30_000;
        source.Priority = 90;
        await db.SaveChangesAsync();
        SourceId = source.Id;

        var second = new Domain.Entities.Source
        {
            Id = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"),
            Code = "scenario-b",
            Kind = "demo",
            AdapterType = Adapter.AdapterType,
            Name = "Сценарий Б",
            Enabled = true,
            Priority = 50,
            PerMinuteLimit = 10_000,
            MaxConcurrentSearches = 8,
            DailyBudget = 30_000,
            BudgetShares = """{"visitors":60,"background":25,"actualization":15}""",
            BudgetTimezone = "Europe/Moscow"
        };
        db.Sources.Add(second);
        await db.SaveChangesAsync();
        SecondSourceId = second.Id;
        Adapter.ResetDefaults(Today);
        await Services.GetRequiredService<TravelAgency.Supplier.Application.Hosting.ISourceHost>()
            .ReloadAsync(CancellationToken.None);
    }

    public async Task ResetAsync()
    {
        Adapter.ResetDefaults(Today);
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.ExecuteSqlRawAsync("""
            DELETE FROM showcase_direction_log;
            DELETE FROM showcase_direction_suggestions;
            DELETE FROM price_from;
            DELETE FROM showcase_direction_days;
            DELETE FROM showcase_directions;
            DELETE FROM search_offers;
            DELETE FROM search_sessions;
            """);
        db.HotelMappings.RemoveRange(db.HotelMappings);
        db.Hotels.RemoveRange(db.Hotels);
        db.SourceDictionaryMaps.RemoveRange(db.SourceDictionaryMaps);
        db.Resorts.RemoveRange(db.Resorts);
        db.Countries.RemoveRange(db.Countries);
        db.DepartureCities.RemoveRange(db.DepartureCities);
        db.Operators.RemoveRange(db.Operators);
        db.Runs.RemoveRange(db.Runs);
        db.SourceBudgetDays.RemoveRange(db.SourceBudgetDays);
        foreach (var source in await db.Sources.ToListAsync())
        {
            source.PerMinuteLimit = 10_000;
            source.DailyBudget = 30_000;
            source.Enabled = true;
            source.DisabledUntil = null;
            source.ConsecutiveFailures = 0;
            source.BudgetShares = """{"visitors":60,"background":25,"actualization":15}""";
        }

        await db.SaveChangesAsync();
        await Services.GetRequiredService<TravelAgency.Supplier.Application.Hosting.ISourceHost>()
            .ReloadAsync(CancellationToken.None);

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
                ["Sources:scenario:Enabled"] = "true",
                ["Sources:scenario:AdapterType"] = "price-from-scenario-adapter",
                ["Sources:scenario:Name"] = "Сценарий слепков",
                ["SupplierSearch:PollIntervalMs"] = "20",
                ["SupplierSearch:PageSize"] = "20",
                ["SupplierSearch:SessionMinutes"] = "15",
                ["SupplierHost:SearchTimeoutSeconds"] = "30"
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<ISourceAdapter>(Adapter);

            services.RemoveAll<DbContextOptions<SupplierDbContext>>();
            services.RemoveAll<SupplierDbContext>();
            services.AddDbContext<SupplierDbContext>(options => options.UseNpgsql(_postgres.GetConnectionString()));

            foreach (var hosted in services.Where(d => d.ImplementationType == typeof(SourceSchedulerWorker)).ToList())
                services.Remove(hosted);
            foreach (var hosted in services.Where(d => d.ImplementationType?.Name == "PriceFromCleanupWorker").ToList())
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
}

public sealed class PriceFromScenarioAdapter : ISourceAdapter
{
    public string AdapterType => "price-from-scenario-adapter";
    public SourceCapabilities Capabilities { get; set; } =
        SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
        | SourceCapabilities.PriceList | SourceCapabilities.Actualize | SourceCapabilities.HotOffers;

    public int StartSearchCalls;
    public int PollSearchCalls;
    public int PriceListCalls;
    public int HotOfferCalls;
    public ConcurrentBag<SourceSearchQuery> SearchQueries { get; } = [];
    public ConcurrentBag<PriceListScope> PriceListScopes { get; } = [];
    public ConcurrentBag<HotOfferScope> HotOfferScopes { get; } = [];
    public ConcurrentBag<BudgetShareKindLog> Shares { get; } = [];

    public List<SourceOffer> SearchOffers { get; set; } = [];
    public List<SourceOffer> PriceListOffers { get; set; } = [];
    public List<SourceOffer> HotOffers { get; set; } = [];
    public int SearchPollsBeforeComplete { get; set; } = 1;
    public bool HangSearch { get; set; }

    public List<DictionaryItem> Countries { get; set; } = [];
    public List<DictionaryItem> Resorts { get; set; } = [];
    public List<DictionaryItem> DepartureCities { get; set; } = [];
    public List<DictionaryItem> Meals { get; set; } = [];
    public List<DictionaryItem> Operators { get; set; } = [];
    public List<SourceHotel> Hotels { get; set; } = [];

    private readonly ConcurrentDictionary<string, int> _polls = new(StringComparer.Ordinal);
    private DateOnly _today;

    public DateOnly Today => _today;

    public void ResetDefaults(DateOnly today)
    {
        _today = today;
        StartSearchCalls = 0;
        PollSearchCalls = 0;
        PriceListCalls = 0;
        HotOfferCalls = 0;
        SearchQueries.Clear();
        PriceListScopes.Clear();
        HotOfferScopes.Clear();
        Shares.Clear();
        SearchPollsBeforeComplete = 1;
        HangSearch = false;
        _polls.Clear();
        Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
            | SourceCapabilities.PriceList | SourceCapabilities.Actualize | SourceCapabilities.HotOffers;
        Countries = [Item("TR", "Турция"), Item("EG", "Египет")];
        Resorts =
        [
            new DictionaryItem("TR1", "Анталья", "TR", Empty()),
            new DictionaryItem("TR2", "Кемер", "TR", Empty()),
            new DictionaryItem("EG1", "Хургада", "EG", Empty())
        ];
        DepartureCities = [Item("MOW", "Москва"), Item("LED", "Петербург")];
        Meals = [Item("AI", "Все включено"), Item("BB", "Завтрак")];
        Operators = [Item("OP1", "Оператор Альфа"), Item("OP2", "Оператор Бета")];
        Hotels =
        [
            new SourceHotel("H001", "Отель TR 1", "TR", "TR1", 5, 36.80, 30.70),
            new SourceHotel("H002", "Отель TR 2", "TR", "TR2", 4, 36.60, 30.50),
            new SourceHotel("H003", "Отель EG 1", "EG", "EG1", 3, 27.20, 33.80)
        ];
        SearchOffers = [Offer("H001", "OP1", 80_000, "ref-search-1")];
        PriceListOffers = [Offer("H001", "OP1", 75_000, "ref-price-1")];
        HotOffers = [Offer("H001", "OP2", 70_000, "ref-hot-1")];
    }

    public Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct)
    {
        IReadOnlyList<DictionaryItem> items = kind switch
        {
            DictionaryKind.Countries => Countries,
            DictionaryKind.Resorts => Resorts,
            DictionaryKind.DepartureCities => DepartureCities,
            DictionaryKind.Meals => Meals,
            DictionaryKind.Operators => Operators,
            _ => []
        };
        return Task.FromResult(new DictionaryPage(items, null));
    }

    public Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
        => Task.FromResult(new HotelPage(Hotels, null));

    public Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
    {
        Interlocked.Increment(ref StartSearchCalls);
        SearchQueries.Add(query);
        var id = "search-" + Guid.NewGuid().ToString("N");
        _polls[id] = 0;
        return Task.FromResult(new SearchHandle(id, new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero)));
    }

    public Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
    {
        Interlocked.Increment(ref PollSearchCalls);
        var poll = _polls.AddOrUpdate(handle.SourceSearchId, 1, (_, current) => current + 1);
        if (HangSearch)
            return Task.FromResult(new SearchPoll(10, false, SearchOffers, poll.ToString()));

        var completed = poll >= SearchPollsBeforeComplete;
        var offers = poll == 1 ? SearchOffers : [];
        return Task.FromResult(new SearchPoll(completed ? 100 : 40, completed, offers, completed ? null : poll.ToString()));
    }

    public Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
    {
        Interlocked.Increment(ref PriceListCalls);
        PriceListScopes.Add(scope);
        return Task.FromResult(new PriceListPage(PriceListOffers, null));
    }

    public Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
    {
        Interlocked.Increment(ref HotOfferCalls);
        HotOfferScopes.Add(scope);
        return Task.FromResult(new HotOfferPage(HotOffers));
    }

    public Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
        => Task.FromResult(new ActualizeResult(ActualizeStatus.Confirmed, null, [], [], null, null));

    public Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
        => Task.FromResult(new SourceHealth(true, null));

    public SourceOffer Offer(
        string hotel,
        string operatorCode,
        decimal price,
        string offerRef,
        int nights = 7,
        int adults = 2,
        IReadOnlyList<int>? children = null,
        DateOnly? departure = null,
        string meal = "AI",
        string currency = "RUB",
        decimal? priceRub = null,
        string city = "MOW")
        => new(
            offerRef, operatorCode, hotel, city, departure ?? _today.AddDays(14), nights, adults, children ?? [],
            "Стандарт", "STD", "2ADL", meal, true, price, currency, priceRub ?? (currency == "RUB" ? price : null),
            Availability.Available, Availability.Available, Availability.Available, true,
            "https://operator.example/tour/" + offerRef);

    private static DictionaryItem Item(string code, string name) => new(code, name, null, Empty());
    private static IReadOnlyDictionary<string, string> Empty() => new Dictionary<string, string>();
}

public sealed record BudgetShareKindLog(string Method);
