using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Moq;
using Testcontainers.PostgreSql;
using TravelAgency.Chat.API.Hubs;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Chat.Infrastructure.Persistence;
using TravelAgency.Chat.Infrastructure.Repositories;
using TravelAgency.Shared.Contracts.Authorization;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests;

/// <summary>
/// WebApplicationFactory for Chat API integration tests. Uses TestContainers PostgreSQL.
/// Mocks IBookingGrpcClient to avoid real Booking gRPC calls.
/// Mocks ICurrentUserService so SignalR Hub context has valid UserId (HttpContext.User not populated in test server).
/// </summary>
public sealed class ChatApiApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>
    /// Test user ID used when ICurrentUserService is mocked. Matches JwtTokenHelper when used with same Guid.
    /// </summary>
    public static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly PostgreSqlContainer? _postgres;
    private readonly string? _externalConnectionString;

    public ChatApiApplicationFactory()
    {
        _postgres = new PostgreSqlBuilder()
            .WithDatabase("TravelAgency_Chat_Test")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();
    }

    private ChatApiApplicationFactory(string connectionString)
    {
        _externalConnectionString = connectionString;
    }

    /// <summary>
    /// Подмена IBookingGrpcClient. По умолчанию пустые успешные ответы новых методов.
    /// </summary>
    public Mock<IBookingGrpcClient> BookingGrpcClientMock { get; } = new();

    public Mock<IIdentityGrpcClient> IdentityGrpcClientMock { get; } = new();

    public Mock<IMediaGrpcClient> MediaGrpcClientMock { get; } = new();

    public MutableClock Clock { get; } = new(new DateTimeOffset(2026, 1, 15, 10, 0, 0, TimeSpan.Zero));

    /// <summary>
    /// Mock for ICurrentUserService. Returns valid UserId for SignalR tests where HttpContext.User is empty.
    /// </summary>
    public Mock<ICurrentUserService> CurrentUserServiceMock { get; } = new();

    public MemorySessionRevocationStore Sessions { get; } = new();

    public ManualSessionRevocationListener Revocations { get; } = new();

    public ChatEventProbe Events { get; } = new();

    public PresenceVisitGate VisitGate { get; } = new();

    public CollectingLoggerProvider Logs { get; } = new();

    public async Task InitializeAsync()
    {
        if (_postgres is not null)
            await _postgres.StartAsync();
    }

    public new async Task DisposeAsync()
    {
        if (_postgres is not null)
            await _postgres.DisposeAsync();
        await base.DisposeAsync();
    }

    /// <summary>Второй хост на той же базе: пустой реестр, как после перезапуска Chat.</summary>
    public ChatApiApplicationFactory CreateRestartedHost() => new(ConnectionString);

    private string ConnectionString => _externalConnectionString ?? _postgres!.GetConnectionString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:ChatDb", "Host=localhost;Database=chat_test_placeholder");
        builder.UseSetting("JwtSettings:SigningKey", "TestSigningKeyWithAtLeast32CharactersForHMAC");
        builder.UseSetting("ASPNETCORE_RUN_MIGRATIONS", "true");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:ChatDb"] = "Host=localhost;Database=chat_test_placeholder",
                ["ConnectionStrings:Redis"] = string.Empty, // Disable Redis for tests
                ["ASPNETCORE_RUN_MIGRATIONS"] = "true",
                ["JwtSettings:SigningKey"] = "TestSigningKeyWithAtLeast32CharactersForHMAC",
                ["GrpcSettings:InternalServiceToken"] = "test-internal-token",
            });
        });

        // ConfigureTestServices runs AFTER AddChatInfrastructure. Replace ChatDbContext with one that uses
        // Testcontainers connection string directly (config override doesn't work - DbContext is registered
        // before our override is applied). MessageRepository resolves ChatDbContext from DI, so no re-registration needed.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<ChatDbContext>>();
            services.RemoveAll<ChatDbContext>();

            var options = new DbContextOptionsBuilder<ChatDbContext>()
                .UseNpgsql(ConnectionString)
                .Options;

            services.AddScoped<ChatDbContext>(sp => new ChatDbContext(options));
            services.AddScoped<DbContextOptions<ChatDbContext>>(_ => options);

            ApplyConversationClientDefaults();

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            services.RemoveAll<IBookingGrpcClient>();
            services.AddSingleton<IBookingGrpcClient>(_ => BookingGrpcClientMock.Object);

            services.RemoveAll<IIdentityGrpcClient>();
            services.AddSingleton<IIdentityGrpcClient>(_ => IdentityGrpcClientMock.Object);

            services.RemoveAll<IMediaGrpcClient>();
            services.AddSingleton<IMediaGrpcClient>(_ => MediaGrpcClientMock.Object);

            // SignalR в WebApplicationFactory не заполняет HttpContext.User. Отправка читает пользователя из этой подмены.
            CurrentUserServiceMock
                .Setup(x => x.UserId)
                .Returns(TestUserId);
            CurrentUserServiceMock
                .Setup(x => x.Role)
                .Returns(AppRoles.Client);
            CurrentUserServiceMock
                .Setup(x => x.IsAuthenticated)
                .Returns(true);
            CurrentUserServiceMock
                .Setup(x => x.Email)
                .Returns(string.Empty);
            CurrentUserServiceMock
                .Setup(x => x.DisplayName)
                .Returns("Test User");
            CurrentUserServiceMock
                .Setup(x => x.Rights)
                .Returns([]);

            services.RemoveAll<ICurrentUserService>();
            services.AddSingleton<ICurrentUserService>(_ => CurrentUserServiceMock.Object);

            services.RemoveAll<ISessionRevocationStore>();
            services.RemoveAll<ISessionRevocationListener>();
            services.AddSingleton<ISessionRevocationStore>(Sessions);
            services.AddSingleton<ISessionRevocationListener>(Revocations);

            services.RemoveAll<IChatEventPublisher>();
            services.AddSingleton<IChatEventPublisher>(sp => new ProbeChatEventPublisher(
                sp.GetRequiredService<SignalRChatEventPublisher>(),
                Events));
            services.AddSingleton<Serilog.Core.ILogEventSink>(_ => new CollectingSerilogSink(Logs));

            services.RemoveAll<IChatPresenceRepository>();
            services.AddScoped<PresenceRepository>();
            services.AddSingleton(VisitGate);
            services.AddScoped<IChatPresenceRepository>(sp => new GatedPresenceRepository(
                sp.GetRequiredService<PresenceRepository>(),
                sp.GetRequiredService<PresenceVisitGate>()));
        });

        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
    }

    /// <summary>Возвращает подмены Booking и Identity к пустым успешным ответам новых методов.</summary>
    public void ApplyConversationClientDefaults()
    {
        BookingGrpcClientMock.Reset();
        IdentityGrpcClientMock.Reset();
        BookingGrpcClientMock
            .Setup(x => x.ListManagerClientIdsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<Guid>.Ok([]));
        BookingGrpcClientMock
            .Setup(x => x.GetClientBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteList<ClientBookingSnapshot>.Ok([]));
        BookingGrpcClientMock
            .Setup(x => x.GetBookingClientAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BookingClientLink(BookingClientStatus.NotFound, null));

        IdentityGrpcClientMock
            .Setup(x => x.GetUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid userId, CancellationToken _) => IdentityUserLookup.Unavailable(userId));
        IdentityGrpcClientMock
            .Setup(x => x.GetUsersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns((IReadOnlyCollection<Guid> ids, CancellationToken ct) => JoinUsersAsync(ids, ct));

        MediaGrpcClientMock
            .Setup(x => x.GetFilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        MediaGrpcClientMock
            .Setup(x => x.BindChatAttachmentsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) => ids.Distinct().ToArray());

        Clock.UtcNow = new DateTimeOffset(2026, 1, 15, 10, 0, 0, TimeSpan.Zero);
    }

    private async Task<IdentityUsersLookup> JoinUsersAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var found = new List<IdentityUserLookup>();
        var unavailable = false;
        foreach (var id in ids.Distinct())
        {
            var lookup = await IdentityGrpcClientMock.Object.GetUserAsync(id, ct);
            if (lookup is null || lookup.Status == IdentityLookupStatus.Unavailable)
            {
                unavailable = true;
                continue;
            }

            if (lookup.Status == IdentityLookupStatus.Found)
                found.Add(lookup);
        }

        return unavailable ? IdentityUsersLookup.Unavailable() : IdentityUsersLookup.Ok(found);
    }
}

public sealed class MutableClock(DateTimeOffset utcNow) : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow() => UtcNow;
}
