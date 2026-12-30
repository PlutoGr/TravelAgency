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

namespace TravelAgency.Supplier.IntegrationTests.CrossSource;

public sealed class ParallelMergeApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_supplier_parallel")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));
    public ControllableSearchAdapter Priority { get; } = new("priority-source", SourceCapabilities.OnlineSearch | SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.Actualize);
    public ControllableSearchAdapter Other { get; } = new("other-source", SourceCapabilities.OnlineSearch | SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.Actualize);
    public Guid PriorityId { get; private set; }
    public Guid OtherId { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(Clock.GetUtcNow().UtcDateTime);

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        using var client = CreateClient();
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.MigrateAsync();
        Priority.Reset(Today);
        Other.Reset(Today);
        var priority = await EnsureSourceAsync(db, "priority-src", Priority.AdapterType, 10);
        var other = await EnsureSourceAsync(db, "other-src", Other.AdapterType, 50);
        PriorityId = priority.Id;
        OtherId = other.Id;
        foreach (var source in await db.Sources.Where(s => s.Code.StartsWith("demo-")).ToListAsync())
            source.Enabled = false;
        await db.SaveChangesAsync();
        await Services.GetRequiredService<TravelAgency.Supplier.Application.Hosting.ISourceHost>().ReloadAsync(CancellationToken.None);
    }

    public async Task ResetAsync()
    {
        Priority.Reset(Today);
        Other.Reset(Today);
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM search_offers; DELETE FROM search_sessions; DELETE FROM price_from;");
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
            source.Enabled = source.Id == PriorityId || source.Id == OtherId;
            source.DisabledUntil = null;
            source.ConsecutiveFailures = 0;
            source.PerMinuteLimit = 10_000;
            source.DailyBudget = 30_000;
        }

        await db.SaveChangesAsync();
        await Services.GetRequiredService<TravelAgency.Supplier.Application.Hosting.ISourceHost>().ReloadAsync(CancellationToken.None);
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
                ["ConnectionStrings:SupplierDb"] = _postgres.GetConnectionString(),
                ["GrpcSettings:InternalServiceToken"] = "test-internal-token",
                ["ASPNETCORE_RUN_MIGRATIONS"] = "true",
                ["Sources:demo-aggregator:Enabled"] = "false",
                ["Sources:demo-pricelist:Enabled"] = "false",
                ["SupplierSearch:PollIntervalMs"] = "20",
                ["SupplierSearch:PageSize"] = "2",
                ["SupplierSearch:OfferFreshnessMinutes"] = "10",
                ["SupplierHost:SearchTimeoutSeconds"] = "30"
            });
        });
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<ISourceAdapter>(Priority);
            services.AddSingleton<ISourceAdapter>(Other);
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

    private static async Task<Domain.Entities.Source> EnsureSourceAsync(SupplierDbContext db, string code, string adapterType, int priority)
    {
        var existing = await db.Sources.FirstOrDefaultAsync(s => s.Code == code);
        if (existing is not null)
        {
            existing.AdapterType = adapterType;
            existing.Enabled = true;
            existing.Priority = priority;
            existing.PerMinuteLimit = 10_000;
            existing.DailyBudget = 30_000;
            await db.SaveChangesAsync();
            return existing;
        }

        var created = new Domain.Entities.Source
        {
            Id = Guid.NewGuid(),
            Code = code,
            Kind = "demo",
            AdapterType = adapterType,
            Name = code,
            Enabled = true,
            Priority = priority,
            PerMinuteLimit = 10_000,
            MaxConcurrentSearches = 8,
            DailyBudget = 30_000
        };
        db.Sources.Add(created);
        await db.SaveChangesAsync();
        return created;
    }
}

public sealed class ControllableSearchAdapter : ISourceAdapter
{
    public ControllableSearchAdapter(string adapterType, SourceCapabilities capabilities)
    {
        AdapterType = adapterType;
        Capabilities = capabilities;
    }

    public string AdapterType { get; }
    public SourceCapabilities Capabilities { get; }
    public TaskCompletionSource Started { get; private set; } = NewSignal();
    public TaskCompletionSource Release { get; set; } = NewSignal();
    public TaskCompletionSource ActualizeStarted { get; private set; } = NewSignal();
    public TaskCompletionSource ActualizeRelease { get; set; } = NewSignal();
    public bool HoldStart { get; set; }
    public bool FailStart { get; set; }
    public bool HangPoll { get; set; }
    public bool HoldAfterFirstPoll { get; set; }
    public bool HoldActualize { get; set; }
    public decimal Price { get; set; } = 80_000;
    public string OperatorCode { get; set; } = "OP1";
    public IReadOnlyList<SourceOffer>? CustomOffers { get; set; }
    public IReadOnlyList<SourceOffer>? SecondPollOffers { get; set; }
    public int StartCalls;
    public int PollCalls;
    private DateOnly _today;

    public void Reset(DateOnly today)
    {
        _today = today;
        Started = NewSignal();
        Release = NewSignal();
        ActualizeStarted = NewSignal();
        ActualizeRelease = NewSignal();
        HoldStart = false;
        FailStart = false;
        HangPoll = false;
        HoldAfterFirstPoll = false;
        HoldActualize = false;
        Price = 80_000;
        OperatorCode = "OP1";
        CustomOffers = null;
        SecondPollOffers = null;
        StartCalls = 0;
        PollCalls = 0;
    }

    public Task<DictionaryPage> GetDictionaryAsync(DictionaryKind kind, string? cursor, CancellationToken ct)
    {
        IReadOnlyList<DictionaryItem> items = kind switch
        {
            DictionaryKind.Countries => [Item("TR", "Турция")],
            DictionaryKind.Resorts => [new DictionaryItem("TR1", "Анталья", "TR", Empty())],
            DictionaryKind.DepartureCities => [Item("MOW", "Москва")],
            DictionaryKind.Meals => [Item("AI", "Все включено")],
            DictionaryKind.Operators => [Item("OP1", "Оператор Альфа"), Item("OP2", "Оператор Бета")],
            _ => []
        };
        return Task.FromResult(new DictionaryPage(items, null));
    }

    public Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
        => Task.FromResult(new HotelPage([new SourceHotel("H001", "Отель Параллель", "TR", "TR1", 5, 36.8, 30.7)], null));

    public async Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
    {
        Interlocked.Increment(ref StartCalls);
        Started.TrySetResult();
        if (FailStart)
            throw new SourceContractException("Источник недоступен.");
        if (HoldStart)
            await Release.Task.WaitAsync(ct);
        return new SearchHandle(Guid.NewGuid().ToString("N"), new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));
    }

    public async Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
    {
        Interlocked.Increment(ref PollCalls);
        if (HangPoll)
            await Release.Task.WaitAsync(ct);
        if (SecondPollOffers is not null)
        {
            if (Volatile.Read(ref PollCalls) == 1)
                return new SearchPoll(50, false, CustomOffers ?? [], null);
            if (HoldAfterFirstPoll)
                await Release.Task.WaitAsync(ct);
            return new SearchPoll(100, true, SecondPollOffers, null);
        }
        if (CustomOffers is not null)
            return new SearchPoll(100, true, CustomOffers, null);
        var offer = Offer(OperatorCode, Price, AdapterType + "-ref");
        return new SearchPoll(100, true, [offer], null);
    }

    public Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
        => throw new NotSupportedException();

    public Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
        => Task.FromResult(new HotOfferPage([]));

    public async Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
    {
        ActualizeStarted.TrySetResult();
        if (HoldActualize)
            await ActualizeRelease.Task.WaitAsync(ct);
        return new ActualizeResult(ActualizeStatus.Confirmed, Offer(OperatorCode, Price, offer.Value), [], [], Price, "RUB");
    }

    public Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
        => Task.FromResult(new SourceHealth(true, null));

    public SourceOffer Offer(string operatorCode, decimal price, string offerRef)
        => new(offerRef, operatorCode, "H001", "MOW", _today.AddDays(14), 7, 2, [],
            "Стандарт", "STD", "2ADL", "AI", true, price, "RUB", price,
            Availability.Available, Availability.Available, Availability.Available, true, null);

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static DictionaryItem Item(string code, string name) => new(code, name, null, Empty());
    private static IReadOnlyDictionary<string, string> Empty() => new Dictionary<string, string>();
}
