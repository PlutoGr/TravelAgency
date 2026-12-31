using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TravelAgency.Booking.Infrastructure.Outbox;
using Microsoft.IdentityModel.Tokens;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Infrastructure.Persistence;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.IntegrationTests;

public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    public static readonly Guid DefaultOfferId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    public static readonly DateTime SnapshotAt = new(2026, 3, 10, 10, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;

    public Mock<IIdentityGrpcClient> IdentityGrpcClientMock { get; } = new();
    public Mock<ISupplierGrpcClient> SupplierGrpcClientMock { get; } = new();

    public CustomWebApplicationFactory()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        SupplierGrpcClientMock
            .Setup(s => s.GetHotelSummariesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                ids.Select(id => new OfferHotelData(id, "Отель", "Турция", "Анталья", 5)).ToList());

        SupplierGrpcClientMock
            .Setup(s => s.GetOfferSnapshotAsync(
                It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid offerId, bool _, int adults, IReadOnlyList<int> childAges, CancellationToken _) =>
                OfferSnapshotResult.Ok(DefaultOfferSnapshot(offerId, adults, childAges)));

        IdentityGrpcClientMock
            .Setup(c => c.GetUserSummaryAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UserSummary?)null);
        IdentityGrpcClientMock
            .Setup(c => c.GetUsersSummariesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                IdentityUsersRead.Ok(ids.Select(id => new UserSummary(
                    id.ToString(), "manager@example.com", "Test", "Manager", "Manager")).ToList()));
    }

    public static OfferSnapshotData DefaultOfferSnapshot(
        Guid offerId,
        int adults = 2,
        IReadOnlyList<int>? childAges = null) =>
        new(
            1, offerId,
            new OfferHotelData(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Отель TR 1", "Турция", "Анталья", 5),
            "Москва", new DateOnly(2026, 3, 24), new DateOnly(2026, 3, 31), 7, adults, childAges ?? [],
            "Стандарт", "AI", "Всё включено", true, [], "91000", null, null, [],
            "available", "available", true, true, "2026-03-10T10:00:00.0000000Z", "2026-03-10T10:00:00.0000000Z",
            new OfferStaffData("scenario", "Сценарий поиска", "OP1", "Оператор Альфа", "ref-op1-a", null));

    public Guid SeedTourBooking(
        Guid clientId,
        Guid? tourId = null,
        string title = "Test Tour",
        bool removed = false,
        Guid? assignedManagerId = null,
        bool withSnapshot = true)
    {
        var booking = BookingEntity.Create(clientId, tourId ?? Guid.NewGuid(), "снимок", assignedManagerId);
        booking.RememberTourSnapshot(title, 7);
        if (withSnapshot)
        {
            var snapshot = BookingSubjectSnapshot.Create(
                booking.Id,
                title,
                new DateOnly(2026, 4, 10),
                new DateOnly(2026, 4, 17),
                7,
                "Турция",
                "Описание",
                120000m,
                "RUB",
                7,
                SnapshotAt);
            if (removed)
                snapshot.MarkTourRemoved();
            booking.AttachSubjectSnapshot(snapshot);
        }

        UseDbContext(db =>
        {
            db.Bookings.Add(booking);
            db.SaveChanges();
        });
        return booking.Id;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:BookingDb", "Server=localhost;Database=TestDb;");
        builder.UseSetting("JwtSettings:SigningKey", "TestSigningKeyWithAtLeast32CharactersForHMAC");
        builder.UseSetting("ASPNETCORE_RUN_MIGRATIONS", "false");

        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.AddConsole();
            logging.SetMinimumLevel(LogLevel.Warning);
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<BookingDbContext>>();
            services.RemoveAll<BookingDbContext>();

            var sqliteOptions = new DbContextOptionsBuilder<BookingDbContext>()
                .UseSqlite(_connection)
                .Options;

            services.AddScoped<BookingDbContext>(_ => new BookingDbContext(sqliteOptions));
            services.AddScoped<DbContextOptions<BookingDbContext>>(_ => sqliteOptions);

            services.RemoveAll<IUnitOfWork>();
            services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<BookingDbContext>());

            foreach (var hosted in services.Where(d =>
                         d.ImplementationType == typeof(BookingOutboxDispatchWorker)).ToList())
                services.Remove(hosted);

            services.RemoveAll<IIdentityGrpcClient>();
            services.AddSingleton<IIdentityGrpcClient>(_ => IdentityGrpcClientMock.Object);
            services.RemoveAll<ISupplierGrpcClient>();
            services.AddSingleton<ISupplierGrpcClient>(_ => SupplierGrpcClientMock.Object);

            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = "TestIssuer",
                    ValidAudience = "TestAudience",
                    IssuerSigningKey = new SymmetricSecurityKey(
                        Encoding.UTF8.GetBytes("TestSigningKeyWithAtLeast32CharactersForHMAC")),
                    ClockSkew = TimeSpan.Zero,
                    RoleClaimType = System.Security.Claims.ClaimTypes.Role
                };
            });
        });

        builder.ConfigureAppConfiguration((_, config) =>
        {
            var testSettings = new Dictionary<string, string?>
            {
                ["JwtSettings:Issuer"] = "TestIssuer",
                ["JwtSettings:Audience"] = "TestAudience",
                ["JwtSettings:SigningKey"] = "TestSigningKeyWithAtLeast32CharactersForHMAC",
                ["JwtSettings:AccessTokenExpirationMinutes"] = "15",
                ["JwtSettings:ValidateLifetime"] = "true",
                ["ConnectionStrings:BookingDb"] = "Server=localhost;Database=TestDb;",
                ["GrpcSettings:InternalServiceToken"] = "test-internal-token",
                ["ASPNETCORE_RUN_MIGRATIONS"] = "false",
            };
            config.AddInMemoryCollection(testSettings);
        });
    }

    public void UseDbContext(Action<BookingDbContext> action)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        action(db);
    }

    public void EnsureDbCreated()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        db.Database.EnsureCreated();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
