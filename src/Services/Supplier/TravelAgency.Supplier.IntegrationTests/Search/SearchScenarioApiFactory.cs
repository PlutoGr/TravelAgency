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

namespace TravelAgency.Supplier.IntegrationTests.Search;

public sealed class SearchScenarioApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_supplier_search")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));
    public SearchScenarioAdapter Adapter { get; } = new();
    public Guid SourceId { get; private set; }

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
        await db.SaveChangesAsync();
        SourceId = source.Id;
        Adapter.ResetDefaults(Today);
    }

    public async Task ResetAsync()
    {
        Adapter.ResetDefaults(Today);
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
        var source = await db.Sources.SingleAsync(s => s.Id == SourceId);
        source.PerMinuteLimit = 10_000;
        source.DailyBudget = 30_000;
        source.Enabled = true;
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
                ["Sources:scenario:AdapterType"] = "search-scenario-adapter",
                ["Sources:scenario:Name"] = "Сценарий поиска",
                ["SupplierSearch:PollIntervalMs"] = "20",
                ["SupplierSearch:PageSize"] = "2",
                ["SupplierSearch:SessionMinutes"] = "15",
                ["SupplierSearch:HotSessionLimit"] = "200",
                ["SupplierSearch:ActualizeCacheMinutes"] = "10",
                ["SupplierSearch:ActualizePerMinute"] = "10"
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

public sealed class SearchScenarioAdapter : ISourceAdapter
{
    public string AdapterType => "search-scenario-adapter";
    public SourceCapabilities Capabilities =>
        SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
        | SourceCapabilities.Actualize | SourceCapabilities.HotOffers;

    public int StartSearchCalls;
    public int PollSearchCalls;
    public int ActualizeCalls;
    public bool HangUntilTimeout { get; set; }
    public bool ActualizeFails { get; set; }
    public bool ActualizeNotAvailable { get; set; }
    public decimal? ActualizePriceOverride { get; set; }
    public string ActualizeMealCode { get; set; } = "AI";
    public Availability ActualizeHotelAvailability { get; set; } = Availability.Available;
    public Availability ActualizeFlightThere { get; set; } = Availability.Available;
    public Availability ActualizeFlightBack { get; set; } = Availability.Available;

    public List<DictionaryItem> Countries { get; set; } = [];
    public List<DictionaryItem> Resorts { get; set; } = [];
    public List<DictionaryItem> DepartureCities { get; set; } = [];
    public List<DictionaryItem> Meals { get; set; } = [];
    public List<DictionaryItem> Operators { get; set; } = [];
    public List<SourceHotel> Hotels { get; set; } = [];

    private readonly Dictionary<string, int> _polls = new(StringComparer.Ordinal);
    private DateOnly _today;

    public void ResetDefaults(DateOnly today)
    {
        _today = today;
        StartSearchCalls = 0;
        PollSearchCalls = 0;
        ActualizeCalls = 0;
        HangUntilTimeout = false;
        ActualizeFails = false;
        ActualizeNotAvailable = false;
        ActualizePriceOverride = null;
        ActualizeMealCode = "AI";
        ActualizeHotelAvailability = Availability.Available;
        ActualizeFlightThere = Availability.Available;
        ActualizeFlightBack = Availability.Available;
        _polls.Clear();
        Countries = [Item("TR", "Турция")];
        Resorts = [new DictionaryItem("TR1", "Анталья", "TR", Empty())];
        DepartureCities = [Item("MOW", "Москва")];
        Meals = [Item("AI", "Все включено")];
        Operators = [Item("OP1", "Оператор Альфа"), Item("OP2", "Оператор Бета")];
        Hotels = [new SourceHotel("H001", "Отель TR 1", "TR", "TR1", 5, 36.80, 30.70)];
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
        var id = "search-" + Guid.NewGuid().ToString("N");
        lock (_polls)
            _polls[id] = 0;
        return Task.FromResult(new SearchHandle(id, new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero)));
    }

    public Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
    {
        Interlocked.Increment(ref PollSearchCalls);
        int poll;
        lock (_polls)
        {
            _polls.TryGetValue(handle.SourceSearchId, out poll);
            poll++;
            _polls[handle.SourceSearchId] = poll;
        }

        if (HangUntilTimeout)
        {
            var hanging = poll == 1 ? new[] { Offer("OP1", 90_000, "ref-hang-1") } : Array.Empty<SourceOffer>();
            return Task.FromResult(new SearchPoll(Math.Min(90, poll * 10), false, hanging, poll.ToString()));
        }

        var offers = poll switch
        {
            1 => new[] { Offer("OP1", 80_000, "ref-op1-a"), Offer("OP2", 70_000, "ref-op2-a") },
            2 => new[] { Offer("OP1", 95_000, "ref-op1-b", nights: 8) },
            3 => new[] { Offer("OP1", 96_000, "ref-op1-c", nights: 9) },
            _ => Array.Empty<SourceOffer>()
        };
        var completed = poll >= 4;
        var progress = completed ? 100 : poll * 25;
        return Task.FromResult(new SearchPoll(progress, completed, offers, completed ? null : poll.ToString()));
    }

    public Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
        => Task.FromResult(new HotOfferPage([]));

    public Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
    {
        Interlocked.Increment(ref ActualizeCalls);
        if (ActualizeFails)
            throw new SourceContractException("Источник недоступен.");

        var price = ActualizePriceOverride ?? 80_000;
        var original = Offer("OP1", price, offer.Value, meal: ActualizeMealCode) with
        {
            Hotel = ActualizeHotelAvailability,
            FlightThere = ActualizeFlightThere,
            FlightBack = ActualizeFlightBack
        };
        if (ActualizeNotAvailable)
        {
            return Task.FromResult(new ActualizeResult(
                ActualizeStatus.NotAvailable,
                original with { Hotel = Availability.None },
                [],
                [],
                original.Price,
                "RUB"));
        }

        var status = ActualizePriceOverride is null ? ActualizeStatus.Confirmed : ActualizeStatus.PriceChanged;
        IReadOnlyList<Surcharge> surcharges = ActualizePriceOverride is null
            ? []
            : [new Surcharge("Топливный сбор", 1_500, "RUB")];
        return Task.FromResult(new ActualizeResult(
            status,
            original,
            [new FlightSegment("there", "SU", "SU123", "SVO", "AYT", new DateTime(2026, 3, 24, 8, 0, 0), new DateTime(2026, 3, 24, 12, 0, 0))],
            surcharges,
            original.Price,
            "RUB"));
    }

    public Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
        => Task.FromResult(new SourceHealth(true, null));

    private SourceOffer Offer(string operatorCode, decimal price, string offerRef, int nights = 7, string meal = "AI")
        => new(
            offerRef, operatorCode, "H001", "MOW", _today.AddDays(14), nights, 2, [],
            "Стандарт", "STD", "2ADL", meal, true, price, "RUB", price,
            Availability.Available, Availability.Available, Availability.Available, true,
            "https://operator.example/tour/" + offerRef);

    private static DictionaryItem Item(string code, string name) => new(code, name, null, Empty());
    private static IReadOnlyDictionary<string, string> Empty() => new Dictionary<string, string>();
}
