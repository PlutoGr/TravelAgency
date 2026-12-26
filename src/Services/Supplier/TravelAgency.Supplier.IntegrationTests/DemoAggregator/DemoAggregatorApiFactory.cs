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

namespace TravelAgency.Supplier.IntegrationTests.DemoAggregator;

public sealed class DemoAggregatorApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly bool _enabled;
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_supplier_demo")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));

    public DemoAggregatorApiFactory(bool enabled) => _enabled = enabled;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        using var client = CreateClient();
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.MigrateAsync();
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
                ["Sources:demo-aggregator:AdapterType"] = "demo-aggregator",
                ["Sources:demo-aggregator:Enabled"] = _enabled ? "true" : "false",
                ["Sources:demo-aggregator:Seed"] = "446",
                ["Sources:demo-aggregator:ResponseLatencyMs"] = "0",
                ["Sources:demo-aggregator:ErrorShare"] = "0"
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
}
