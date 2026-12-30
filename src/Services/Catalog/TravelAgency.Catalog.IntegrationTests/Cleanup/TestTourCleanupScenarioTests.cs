using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TravelAgency.Catalog.API.Middleware;
using TravelAgency.Catalog.Application.Abstractions;
using TravelAgency.Catalog.Domain.Entities;
using TravelAgency.Catalog.Domain.Enums;
using TravelAgency.Catalog.Infrastructure.Cleanup;
using TravelAgency.Catalog.Infrastructure.Persistence;
using TravelAgency.Catalog.Infrastructure.Seeding;
using TravelAgency.Catalog.IntegrationTests.Helpers;
using TravelAgency.Identity.Infrastructure.Seeding;
using TravelAgency.Shared.Infrastructure.Middleware;
using TravelAgency.Shared.Infrastructure.Seeding;

namespace TravelAgency.Catalog.IntegrationTests.Cleanup;

public sealed class TestTourCleanupScenarioTests
{
    [Fact]
    public async Task Tk3_DryRun_WritesReport_AndDoesNotChangeData()
    {
        await using var host = await CleanupHost.StartAsync(Environments.Staging, delete: true, snapshotsComplete: true);
        var published = PublishedTourSeed.Create("Сухой тур", "Описание сухого тура", 5, 1000m, "RUB", 4);
        host.Seed(db =>
        {
            db.Directions.Add(Direction.Create("Мальдивы", "Мальдивы", "острова"));
            db.Tours.Add(published);
        });
        host.Booking.BookingCount = 2;
        host.Booking.FavoriteCount = 3;
        host.Booking.CompleteSnapshots = false;

        var report = await host.RunAsync();

        report.Status.Should().Be("aborted");
        report.Tours.Should().Contain(t => t.Id == published.Id && t.Title == "Сухой тур");
        report.BookingCount.Should().Be(2);
        report.FavoriteCount.Should().Be(3);
        host.Query(db => db.Tours.Count()).Should().Be(1);
        host.Query(db => db.Directions.Count()).Should().Be(1);

        var admin = host.Client(host.AdminId, "Admin");
        var saved = await admin.GetFromJsonAsync<CleanupReport>("/catalog/manage/cleanup/test-tours");
        saved.Should().NotBeNull();
        saved!.Tours.Should().Contain(t => t.Title == "Сухой тур");
        saved.BookingCount.Should().Be(2);
        saved.FavoriteCount.Should().Be(3);
    }

    [Fact]
    public async Task Tk4_MissingSnapshots_AbortWithoutDeleting()
    {
        await using var host = await CleanupHost.StartAsync(Environments.Staging, delete: true, snapshotsComplete: false);
        var tour = PublishedTourSeed.Create("Без снимка", "Описание тура без снимка", 4, 900m, "RUB", 3);
        host.Seed(db => db.Tours.Add(tour));

        var report = await host.RunAsync();

        report.Status.Should().Be("aborted");
        report.Reason.Should().NotBeNullOrWhiteSpace();
        host.Query(db => db.Tours.Count()).Should().Be(1);
        host.Booking.CompleteCalls.Should().Be(0);
    }

    [Fact]
    public async Task Tk5_BookingUnavailable_DeletesNothing()
    {
        await using var host = await CleanupHost.StartAsync(Environments.Staging, delete: true, snapshotsComplete: true);
        var tour = PublishedTourSeed.Create("Недоступный Booking", "Описание тура", 4, 900m, "RUB", 3);
        host.Seed(db => db.Tours.Add(tour));
        host.Booking.Fail = true;

        var report = await host.RunAsync();

        report.Status.Should().Be("aborted");
        host.Query(db => db.Tours.Count()).Should().Be(1);
        host.Booking.CompleteCalls.Should().Be(0);
    }

    [Fact]
    public async Task Tk6_Cleanup_DeletesToursAndChildren_KeepsDirections()
    {
        await using var host = await CleanupHost.StartAsync(Environments.Staging, delete: true, snapshotsComplete: true);
        var published = PublishedTourSeed.Create("К удалению", "Описание опубликованного тура", 5, 1000m, "RUB", 4);
        var unpublished = PublishedTourSeed.Create("Снятый к удалению", "Описание снятого тура", 5, 1000m, "RUB", 4);
        unpublished.Unpublish();
        var draft = Tour.Create("Черновик к удалению", "Описание черновика тура", TourType.City, "Италия", 3, null);
        host.Seed(db =>
        {
            db.Directions.Add(Direction.Create("Бали", "Индонезия", "остров"));
            db.Tours.AddRange(published, unpublished, draft);
            db.TourComponents.Add(TourComponent.Create(published.Id, "Перелёт"));
        });

        var report = await host.RunAsync();

        report.Status.Should().Be("completed");
        report.Tours.Should().HaveCount(3);
        host.Query(db => db.Tours.Count()).Should().Be(0);
        host.Query(db => db.TourOffers.Count()).Should().Be(0);
        host.Query(db => db.TourDays.Count()).Should().Be(0);
        host.Query(db => db.TourImages.Count()).Should().Be(0);
        host.Query(db => db.TourInclusions.Count()).Should().Be(0);
        host.Query(db => db.TourComponents.Count()).Should().Be(0);
        host.Query(db => db.Directions.Count()).Should().Be(1);
        host.Booking.CompleteCalls.Should().Be(1);
        host.Booking.LastCompletedTourIds.Should().BeEquivalentTo([published.Id, unpublished.Id, draft.Id]);
    }

    [Fact]
    public async Task Cleanup_AbortsWhenTourListChangesBeforeDelete()
    {
        await using var host = await CleanupHost.StartAsync(Environments.Staging, delete: true, snapshotsComplete: true);
        var first = PublishedTourSeed.Create("Первый тур", "Описание первого тура", 4, 800m, "RUB", 2);
        host.Seed(db => db.Tours.Add(first));
        var checks = 0;
        host.Booking.OnCheck = () =>
        {
            checks++;
            if (checks == 2)
            {
                var extra = PublishedTourSeed.Create("Поздний тур", "Описание позднего тура", 4, 800m, "RUB", 2);
                host.Seed(db => db.Tours.Add(extra));
            }
        };

        var report = await host.RunAsync();

        report.Status.Should().Be("aborted");
        report.Reason.Should().Contain("список туров изменился");
        host.Query(db => db.Tours.Count()).Should().Be(2);
        host.Booking.CompleteCalls.Should().Be(0);
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Development", true)]
    [InlineData("Testing", true)]
    [InlineData("Staging", false)]
    public async Task Tk7_Cleanup_DoesNotRunOutsideEnabledStaging(string environment, bool enabled)
    {
        await using var db = await CreateDbAsync();
        var tour = PublishedTourSeed.Create("Остаётся", "Описание оставшегося тура", 4, 800m, "RUB", 2);
        db.Tours.Add(tour);
        await db.SaveChangesAsync();

        var booking = new FakeBookingCleanupClient();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Cleanup:DeleteTestTours"] = enabled ? "true" : "false"
        }).Build();
        var cleanup = new TestTourCleanup(
            db,
            booking,
            new TestEnvironment(environment),
            config,
            TimeProvider.System,
            NullLogger<TestTourCleanup>.Instance);

        var report = await cleanup.RunAsync(CancellationToken.None);

        report.Status.Should().Be("skipped");
        (await db.Tours.CountAsync()).Should().Be(1);
        booking.CompleteCalls.Should().Be(0);
    }

    [Fact]
    public async Task Tk8_CompletedCleanup_DoesNotDeleteLaterTour_AndResumesFavoriteStep()
    {
        await using var host = await CleanupHost.StartAsync(Environments.Staging, delete: true, snapshotsComplete: true);
        var first = PublishedTourSeed.Create("Первый", "Описание первого тура", 4, 800m, "RUB", 2);
        host.Seed(db => db.Tours.Add(first));
        (await host.RunAsync()).Status.Should().Be("completed");

        var later = PublishedTourSeed.Create("Поздний", "Описание позднего тура", 4, 800m, "RUB", 2);
        host.Seed(db => db.Tours.Add(later));
        (await host.RunAsync()).Status.Should().Be("completed");
        host.Query(db => db.Tours.Count()).Should().Be(1);
        host.Query(db => db.Tours.Single().Id).Should().Be(later.Id);

        await using var resume = await CleanupHost.StartAsync(Environments.Staging, delete: true, snapshotsComplete: true);
        var pending = PublishedTourSeed.Create("Прерванный", "Описание прерванного тура", 4, 800m, "RUB", 2);
        resume.Seed(db => db.Tours.Add(pending));
        resume.Booking.FailCompleteOnce = true;
        var interrupted = await resume.RunAsync();
        interrupted.Status.Should().Be("tours_deleted");
        resume.Query(db => db.Tours.Count()).Should().Be(0);

        var finished = await resume.RunAsync();
        finished.Status.Should().Be("completed");
        resume.Booking.CompleteCalls.Should().Be(2);
    }

    [Fact]
    public async Task Tk9_ExplicitDemoCatalogFalse_StopsCatalogSeed_IdentityAndMediaUnchanged()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [DemoSeedGate.SeedDataKey] = "true",
            [DemoSeedGate.DemoCatalogKey] = "false"
        }).Build();
        var staging = new TestEnvironment(Environments.Staging);

        CatalogDataSeeder.ShouldSeed(staging, config).Should().BeFalse();
        IdentityDataSeeder.ShouldSeed(staging, config).Should().BeTrue();
        DemoSeedGate.ShouldSeed(staging, config, includeDemoCatalogFlag: true).Should().BeTrue();

        await using var db = await CreateDbAsync();
        var seeder = new CatalogDataSeeder(
            Scope(db),
            staging,
            config,
            NullLogger<CatalogDataSeeder>.Instance);
        await seeder.StartAsync(CancellationToken.None);
        (await db.Tours.CountAsync()).Should().Be(0);
        (await db.Directions.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CleanupReport_Anonymous401_ClientAndManager403()
    {
        await using var host = await CleanupHost.StartAsync(Environments.Staging, delete: true, snapshotsComplete: true);
        (await host.Anonymous().GetAsync("/catalog/manage/cleanup/test-tours")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await host.Client(Guid.NewGuid(), "Client").GetAsync("/catalog/manage/cleanup/test-tours")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await host.Client(Guid.NewGuid(), "Manager").GetAsync("/catalog/manage/cleanup/test-tours")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await host.Client(host.AdminId, "Admin").GetAsync("/catalog/manage/cleanup/test-tours")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task<CatalogDbContext> CreateDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<CatalogDbContext>().UseSqlite(connection).Options;
        var db = new CatalogDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    private static IServiceScopeFactory Scope(CatalogDbContext db)
    {
        var services = new ServiceCollection();
        services.AddSingleton(db);
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private sealed class TestEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private sealed class FakeBookingCleanupClient : IBookingCleanupClient
    {
        public int BookingCount { get; set; }
        public int FavoriteCount { get; set; }
        public bool CompleteSnapshots { get; set; } = true;
        public bool Fail { get; set; }
        public bool FailCompleteOnce { get; set; }
        public int CompleteCalls { get; private set; }
        public IReadOnlyList<Guid> LastCompletedTourIds { get; private set; } = [];
        public Action? OnCheck { get; set; }

        public Task<(int BookingCount, int FavoriteCount)> CountLinksAsync(
            IReadOnlyCollection<Guid> tourIds,
            CancellationToken cancellationToken = default)
        {
            if (Fail)
                throw new BookingCleanupUnavailableException("Booking недоступен");
            return Task.FromResult((BookingCount, FavoriteCount));
        }

        public Task<(bool Complete, int MissingCount, string Reason)> CheckSnapshotsAsync(
            IReadOnlyCollection<Guid> tourIds,
            CancellationToken cancellationToken = default)
        {
            if (Fail)
                throw new BookingCleanupUnavailableException("Booking недоступен");
            OnCheck?.Invoke();
            return Task.FromResult(CompleteSnapshots
                ? (true, 0, string.Empty)
                : (false, 1, "у 1 заявок нет снимка предмета"));
        }

        public Task CompleteAsync(IReadOnlyCollection<Guid> tourIds, CancellationToken cancellationToken = default)
        {
            CompleteCalls++;
            LastCompletedTourIds = tourIds.ToList();
            if (FailCompleteOnce)
            {
                FailCompleteOnce = false;
                throw new BookingCleanupUnavailableException("Booking недоступен");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class CleanupHost : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly WebApplication _app;
        private readonly TestServer _server;

        public FakeBookingCleanupClient Booking { get; }
        public Guid AdminId { get; } = Guid.NewGuid();

        private CleanupHost(SqliteConnection connection, WebApplication app, TestServer server, FakeBookingCleanupClient booking)
        {
            _connection = connection;
            _app = app;
            _server = server;
            Booking = booking;
        }

        public static async Task<CleanupHost> StartAsync(string environment, bool delete, bool snapshotsComplete)
        {
            var connection = new SqliteConnection("DataSource=:memory:");
            connection.Open();
            var booking = new FakeBookingCleanupClient { CompleteSnapshots = snapshotsComplete };
            var settings = new Dictionary<string, string?>
            {
                ["JwtSettings:Issuer"] = "TestIssuer",
                ["JwtSettings:Audience"] = "TestAudience",
                ["JwtSettings:SigningKey"] = "TestSigningKeyWithAtLeast32CharactersForHMAC",
                ["ConnectionStrings:CatalogDb"] = "DataSource=:memory:",
                ["GrpcSettings:InternalServiceToken"] = "test-internal-token",
                ["ASPNETCORE_RUN_MIGRATIONS"] = "false",
                ["ASPNETCORE_SEED_DATA"] = "false",
                ["Cleanup:DeleteTestTours"] = delete ? "true" : "false"
            };

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
            builder.Configuration.AddInMemoryCollection(settings);
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.Services.AddSingleton<IExceptionMapper, CatalogExceptionMapper>();
            Program.ConfigureServices(builder.Services, builder.Configuration);
            builder.Services.RemoveAll<IMediaFilesClient>();
            builder.Services.AddSingleton<IMediaFilesClient>(new FakeMediaFilesClient());
            builder.Services.RemoveAll<IBookingCleanupClient>();
            builder.Services.AddSingleton<IBookingCleanupClient>(booking);
            foreach (var hosted in builder.Services.Where(d => d.ImplementationType == typeof(TestTourCleanupWorker)
                                                               || d.ImplementationType == typeof(CatalogDataSeeder)).ToList())
                builder.Services.Remove(hosted);

            builder.Services.RemoveAll<DbContextOptions<CatalogDbContext>>();
            builder.Services.RemoveAll<CatalogDbContext>();
            var sqliteOptions = new DbContextOptionsBuilder<CatalogDbContext>().UseSqlite(connection).Options;
            builder.Services.AddScoped(_ => new CatalogDbContext(sqliteOptions));
            builder.Services.AddScoped(_ => sqliteOptions);

            builder.Services.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme,
                options =>
                {
                    options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidateAudience = true,
                        ValidateLifetime = true,
                        ValidateIssuerSigningKey = true,
                        ValidIssuer = "TestIssuer",
                        ValidAudience = "TestAudience",
                        IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
                            System.Text.Encoding.UTF8.GetBytes("TestSigningKeyWithAtLeast32CharactersForHMAC")),
                        ClockSkew = TimeSpan.Zero,
                        RoleClaimType = System.Security.Claims.ClaimTypes.Role
                    };
                });

            var app = builder.Build();
            Program.ConfigurePipeline(app);
            await app.StartAsync();
            var server = (TestServer)app.Services.GetRequiredService<IServer>();
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
                db.Database.EnsureCreated();
            }

            return new CleanupHost(connection, app, server, booking);
        }

        public void Seed(Action<CatalogDbContext> action)
        {
            using var scope = _app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            action(db);
            db.SaveChanges();
        }

        public T Query<T>(Func<CatalogDbContext, T> query)
        {
            using var scope = _app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            return query(db);
        }

        public async Task<CleanupReport> RunAsync()
        {
            using var scope = _app.Services.CreateScope();
            var cleanup = scope.ServiceProvider.GetRequiredService<TestTourCleanup>();
            return await cleanup.RunAsync(CancellationToken.None);
        }

        public HttpClient Anonymous() => _server.CreateClient();

        public HttpClient Client(Guid userId, string role)
        {
            var client = _server.CreateClient();
            var key = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
                System.Text.Encoding.UTF8.GetBytes("TestSigningKeyWithAtLeast32CharactersForHMAC"));
            var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
                issuer: "TestIssuer",
                audience: "TestAudience",
                claims:
                [
                    new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, userId.ToString()),
                    new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, role)
                ],
                expires: new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                signingCredentials: new Microsoft.IdentityModel.Tokens.SigningCredentials(
                    key, Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(token));
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            _server.Dispose();
            await _app.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }
}
