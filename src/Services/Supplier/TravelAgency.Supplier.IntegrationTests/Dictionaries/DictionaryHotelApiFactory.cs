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

namespace TravelAgency.Supplier.IntegrationTests.Dictionaries;

public sealed class DictionaryHotelApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_supplier_dict")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));
    public ScenarioSourceAdapter Adapter { get; } = new();
    public Guid SourceId { get; private set; }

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
        Adapter.ResetDefaults();
    }

    public async Task ResetCatalogAsync()
    {
        Adapter.ResetDefaults();
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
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
                ["Sources:scenario:AdapterType"] = "scenario-adapter",
                ["Sources:scenario:Name"] = "Сценарий справочников"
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

public sealed class ScenarioSourceAdapter : ISourceAdapter
{
    public string AdapterType => "scenario-adapter";
    public SourceCapabilities Capabilities =>
        SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch
        | SourceCapabilities.Actualize | SourceCapabilities.HotOffers;

    public List<DictionaryItem> Countries { get; set; } = [];
    public List<DictionaryItem> Resorts { get; set; } = [];
    public List<DictionaryItem> DepartureCities { get; set; } = [];
    public List<DictionaryItem> Meals { get; set; } = [];
    public List<DictionaryItem> Operators { get; set; } = [];
    public List<SourceHotel> Hotels { get; set; } = [];
    public int HotelPageSize { get; set; }

    public void ResetDefaults()
    {
        Countries =
        [
            Item("TR", "Турция"),
            Item("EG", "Египет")
        ];
        Resorts =
        [
            new DictionaryItem("TR1", "Анталья", "TR", Empty()),
            new DictionaryItem("EG1", "Хургада", "EG", Empty())
        ];
        DepartureCities = [Item("MOW", "Москва"), Item("LED", "СанктПетербург")];
        Meals = [Item("RO", "Без питания"), Item("BB", "Завтрак"), Item("AI", "Все включено")];
        Operators = [Item("OP1", "Оператор 1")];
        Hotels =
        [
            new SourceHotel("H001", "Отель TR 1", "TR", "TR1", 5, 36.80, 30.70),
            new SourceHotel("H002", "Отель EG 1", "EG", "EG1", 4, 27.20, 33.80)
        ];
        HotelPageSize = 0;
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
            DictionaryKind.HotelCategories => [],
            DictionaryKind.Currencies => [],
            _ => []
        };
        return Task.FromResult(new DictionaryPage(items, null));
    }

    public Task<HotelPage> GetHotelsAsync(string? countryCode, string? cursor, CancellationToken ct)
    {
        var hotels = string.IsNullOrWhiteSpace(countryCode)
            ? Hotels
            : Hotels.Where(h => h.CountryCode == countryCode).ToList();
        if (HotelPageSize <= 0)
            return Task.FromResult(new HotelPage(hotels, null));

        var offset = 0;
        if (!string.IsNullOrEmpty(cursor) && (!int.TryParse(cursor, out offset) || offset < 0 || offset > hotels.Count))
            throw new SourceContractException("Курсор страницы задан неверно.");

        var slice = hotels.Skip(offset).Take(HotelPageSize).ToList();
        var nextOffset = offset + slice.Count;
        var next = nextOffset < hotels.Count ? nextOffset.ToString() : null;
        return Task.FromResult(new HotelPage(slice, next));
    }

    public Task<SearchHandle> StartSearchAsync(SourceSearchQuery query, CancellationToken ct)
        => Task.FromResult(new SearchHandle("s", new DateTimeOffset(2026, 3, 10, 9, 0, 0, TimeSpan.Zero)));
    public Task<SearchPoll> PollSearchAsync(SearchHandle handle, CancellationToken ct)
        => Task.FromResult(new SearchPoll(100, true, [], null));
    public Task<PriceListPage> GetPriceListAsync(PriceListScope scope, string? cursor, CancellationToken ct)
        => throw new NotSupportedException();
    public Task<HotOfferPage> GetHotOffersAsync(HotOfferScope scope, CancellationToken ct)
        => Task.FromResult(new HotOfferPage([]));
    public Task<ActualizeResult> ActualizeAsync(SourceOfferRef offer, CancellationToken ct)
        => Task.FromResult(new ActualizeResult(ActualizeStatus.Confirmed, null, [], [], null, null));
    public Task<SourceHealth> CheckHealthAsync(CancellationToken ct)
        => Task.FromResult(new SourceHealth(true, null));

    private static DictionaryItem Item(string code, string name) => new(code, name, null, Empty());
    private static IReadOnlyDictionary<string, string> Empty() => new Dictionary<string, string>();
}
