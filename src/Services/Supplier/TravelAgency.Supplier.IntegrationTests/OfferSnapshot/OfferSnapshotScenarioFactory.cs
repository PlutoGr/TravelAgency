using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;
using TravelAgency.Supplier.API.Extensions;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.IntegrationTests.Helpers;
using TravelAgency.Supplier.IntegrationTests.Search;
using TravelAgency.Testing;

namespace TravelAgency.Supplier.IntegrationTests.OfferSnapshot;

public sealed class OfferSnapshotScenarioFactory : IAsyncLifetime
{
    public const string ServiceToken = "test-internal-token";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_supplier_offer_snapshot")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private readonly KestrelLoopbackListeners _listeners = new();
    private WebApplication? _app;

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));
    public SearchScenarioAdapter Adapter { get; } = new();
    public bool FailNextSave { get; set; }
    public Guid SourceId { get; private set; }
    public string RestAddress { get; private set; } = string.Empty;
    public string GrpcAddress { get; private set; } = string.Empty;
    public IServiceProvider Services => _app!.Services;
    public DateOnly Today => DateOnly.FromDateTime(Clock.GetUtcNow().UtcDateTime);

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing",
            ApplicationName = typeof(Program).Assembly.GetName().Name
        });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Host.AddSupplierSerilog();
        _listeners.Configure(builder.WebHost);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JwtSettings:Issuer"] = JwtTokenHelper.Issuer,
            ["JwtSettings:Audience"] = JwtTokenHelper.Audience,
            ["JwtSettings:SigningKey"] = JwtTokenHelper.SigningKey,
            ["JwtSettings:AccessTokenExpirationMinutes"] = "15",
            ["JwtSettings:ValidateLifetime"] = "true",
            ["ConnectionStrings:SupplierDb"] = _postgres.GetConnectionString(),
            ["GrpcSettings:InternalServiceToken"] = ServiceToken,
            ["ASPNETCORE_RUN_MIGRATIONS"] = "true",
            ["Sources:scenario:Enabled"] = "true",
            ["Sources:scenario:AdapterType"] = "search-scenario-adapter",
            ["Sources:scenario:Name"] = "Сценарий поиска",
            ["SupplierSearch:PollIntervalMs"] = "20",
            ["SupplierSearch:PageSize"] = "20",
            ["SupplierSearch:SessionMinutes"] = "15",
            ["SupplierSearch:HotSessionLimit"] = "200",
            ["SupplierSearch:ActualizeCacheMinutes"] = "10",
            ["SupplierSearch:ActualizePerMinute"] = "10"
        });
        Program.ConfigureServices(builder);
        builder.Services.RemoveAll<TimeProvider>();
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddSingleton<ISourceAdapter>(Adapter);
        builder.Services.RemoveAll<DbContextOptions<SupplierDbContext>>();
        builder.Services.RemoveAll<SupplierDbContext>();
        builder.Services.AddDbContext<SupplierDbContext>(options => options
            .UseNpgsql(_postgres.GetConnectionString())
            .AddInterceptors(new FailNextSaveInterceptor(this)));
        foreach (var hosted in builder.Services.Where(d => d.ImplementationType == typeof(SourceSchedulerWorker)).ToList())
            builder.Services.Remove(hosted);
        builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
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

        _app = builder.Build();
        Program.ConfigurePipeline(_app);
        await _app.StartAsync();

        RestAddress = _listeners.RestAddress;
        GrpcAddress = _listeners.GrpcAddress;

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
        await Services.GetRequiredService<TravelAgency.Supplier.Application.Hosting.ISourceHost>()
            .ReloadAsync(CancellationToken.None);
    }

    public HttpClient CreateRestClient() => new() { BaseAddress = new Uri(RestAddress) };

    public HttpClient CreateAuthorizedClient(string role)
    {
        var client = CreateRestClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(Guid.NewGuid(), role));
        return client;
    }

    public async Task ResetAsync()
    {
        Adapter.ResetDefaults(Today);
        FailNextSave = false;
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

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        _listeners.Dispose();
        await _postgres.DisposeAsync();
    }

    private sealed class FailNextSaveInterceptor(OfferSnapshotScenarioFactory factory) : SaveChangesInterceptor
    {
        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            ThrowIfArmed();
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            ThrowIfArmed();
            return ValueTask.FromResult(result);
        }

        private void ThrowIfArmed()
        {
            if (!factory.FailNextSave)
                return;
            factory.FailNextSave = false;
            throw new IOException("Сохранение не удалось.");
        }
    }
}
