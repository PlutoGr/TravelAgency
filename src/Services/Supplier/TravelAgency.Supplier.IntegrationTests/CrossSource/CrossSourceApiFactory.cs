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
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.IntegrationTests.Helpers;

namespace TravelAgency.Supplier.IntegrationTests.CrossSource;

public sealed class CrossSourceApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_supplier_cross")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));
    public Guid AggregatorId { get; private set; }
    public Guid PricelistId { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(Clock.GetUtcNow().UtcDateTime);

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        using var client = CreateClient();
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.MigrateAsync();
        await WaitSourcesAsync(db);
        var aggregator = await db.Sources.SingleAsync(s => s.Code == "demo-aggregator");
        var pricelist = await db.Sources.SingleAsync(s => s.Code == "demo-pricelist");
        aggregator.Enabled = true;
        aggregator.Priority = 50;
        aggregator.Kind = "aggregator";
        aggregator.PerMinuteLimit = 10_000;
        aggregator.DailyBudget = 30_000;
        pricelist.Enabled = true;
        pricelist.Priority = 10;
        pricelist.Kind = "operator";
        pricelist.PerMinuteLimit = 10_000;
        pricelist.DailyBudget = 30_000;
        await db.SaveChangesAsync();
        AggregatorId = aggregator.Id;
        PricelistId = pricelist.Id;
        await Services.GetRequiredService<TravelAgency.Supplier.Application.Hosting.ISourceHost>()
            .ReloadAsync(CancellationToken.None);
    }

    public async Task ResetAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.ExecuteSqlRawAsync("""
            DELETE FROM price_from;
            DELETE FROM showcase_direction_log;
            DELETE FROM showcase_direction_suggestions;
            DELETE FROM showcase_direction_days;
            DELETE FROM showcase_directions;
            DELETE FROM search_offers;
            DELETE FROM search_sessions;
            """);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM hotel_mappings; DELETE FROM hotels;");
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
            source.DisabledUntil = null;
            source.ConsecutiveFailures = 0;
            source.Enabled = source.Code is "demo-aggregator" or "demo-pricelist";
            source.Priority = source.Code == "demo-pricelist" ? 10 : source.Code == "demo-aggregator" ? 50 : source.Priority;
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
                ["Sources:demo-aggregator:Enabled"] = "true",
                ["Sources:demo-aggregator:Priority"] = "50",
                ["Sources:demo-aggregator:Kind"] = "aggregator",
                ["Sources:demo-aggregator:ResponseLatencyMs"] = "0",
                ["Sources:demo-aggregator:ErrorShare"] = "0",
                ["Sources:demo-pricelist:Enabled"] = "true",
                ["Sources:demo-pricelist:Priority"] = "10",
                ["Sources:demo-pricelist:Kind"] = "operator",
                ["Sources:demo-pricelist:ResponseLatencyMs"] = "0",
                ["Sources:demo-pricelist:ErrorShare"] = "0",
                ["SupplierSearch:PollIntervalMs"] = "20",
                ["SupplierSearch:PageSize"] = "20",
                ["SupplierSearch:OfferFreshnessMinutes"] = "10",
                ["SupplierHost:SearchTimeoutSeconds"] = "30"
            });
        });
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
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

    private static async Task WaitSourcesAsync(SupplierDbContext db)
    {
        for (var i = 0; i < 50; i++)
        {
            if (await db.Sources.CountAsync(s => s.Code == "demo-aggregator" || s.Code == "demo-pricelist") == 2)
                return;
            await Task.Delay(50);
        }
    }
}
