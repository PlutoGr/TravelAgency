using System.Data;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Infrastructure.Outbox;
using TravelAgency.Booking.Infrastructure.Persistence;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.IntegrationTests.Bookings;

/// <summary>
/// Booking API on real Postgres without Catalog. Old tour bookings are seeded with a saved snapshot.
/// </summary>
public sealed class ProposalUtcWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public static readonly DateTime CatalogSnapshotTakenAtUtc = new(2026, 4, 4, 10, 15, 30, DateTimeKind.Utc);
    public static readonly Guid DefaultOfferId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_booking_proposal_utc")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public Mock<IIdentityGrpcClient> IdentityGrpcClientMock { get; } = new();
    public Mock<ISupplierGrpcClient> SupplierGrpcClientMock { get; } = new();

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        SupplierGrpcClientMock
            .Setup(s => s.GetHotelSummariesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                ids.Select(id => new OfferHotelData(id, "Отель", "Турция", "Анталья", 5)).ToList());
        SupplierGrpcClientMock
            .Setup(s => s.GetOfferSnapshotAsync(
                It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid offerId, bool _, int adults, IReadOnlyList<int> childAges, CancellationToken _) =>
                OfferSnapshotResult.Ok(new OfferSnapshotData(
                    1, offerId,
                    new OfferHotelData(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Отель TR 1", "Турция", "Анталья", 5),
                    "Москва", new DateOnly(2026, 3, 24), new DateOnly(2026, 3, 31), 7, adults, childAges,
                    "Стандарт", "AI", "Всё включено", true, [], "91000", null, null, [],
                    "available", "available", true, true, "2026-03-10T10:00:00.0000000Z", "2026-03-10T10:00:00.0000000Z",
                    new OfferStaffData("scenario", "Сценарий поиска", "OP1", "Оператор Альфа", "ref-op1-a", null))));

        using var client = CreateClient();
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        await db.Database.MigrateAsync();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    public Guid SeedTourBooking(Guid clientId, Guid? assignedManagerId = null)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var booking = BookingEntity.Create(clientId, Guid.NewGuid(), null, assignedManagerId);
        booking.RememberTourSnapshot("Мальдивы", 7);
        booking.AttachSubjectSnapshot(BookingSubjectSnapshot.Create(
            booking.Id,
            "Мальдивы",
            null,
            null,
            7,
            "Мальдивы",
            "Снимок каталога",
            289000m,
            "RUB",
            7,
            CatalogSnapshotTakenAtUtc));
        db.Bookings.Add(booking);
        db.SaveChanges();
        return booking.Id;
    }

    public async Task<DateTime> ReadSnapshotTakenAtAsync(Guid bookingId)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText =
            """SELECT "TourSnapshot_SnapshotTakenAt" FROM "Proposals" WHERE "BookingId" = @bookingId""";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "bookingId";
        parameter.Value = bookingId;
        command.Parameters.Add(parameter);

        var value = await command.ExecuteScalarAsync();
        return (DateTime)value!;
    }

    public async Task<IReadOnlyList<int>> ReadStatusHistoryAsync(Guid bookingId)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT \"Status\" FROM \"BookingStatusHistories\" WHERE \"BookingId\" = @bookingId ORDER BY \"ChangedAt\"";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "bookingId";
        parameter.Value = bookingId;
        command.Parameters.Add(parameter);

        var statuses = new List<int>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            statuses.Add(reader.GetInt32(0));

        return statuses;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:BookingDb", "Host=localhost;Database=travel_booking_placeholder");
        builder.UseSetting("JwtSettings:SigningKey", "TestSigningKeyWithAtLeast32CharactersForHMAC");
        builder.UseSetting("ASPNETCORE_RUN_MIGRATIONS", "false");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:Issuer"] = "TestIssuer",
                ["JwtSettings:Audience"] = "TestAudience",
                ["JwtSettings:SigningKey"] = "TestSigningKeyWithAtLeast32CharactersForHMAC",
                ["JwtSettings:AccessTokenExpirationMinutes"] = "15",
                ["JwtSettings:ValidateLifetime"] = "true",
                ["ConnectionStrings:BookingDb"] = "Host=localhost;Database=travel_booking_placeholder",
                ["GrpcClients:IdentityServiceUrl"] = "http://127.0.0.1:1",
                ["GrpcSettings:InternalServiceToken"] = "test-internal-token",
                ["ASPNETCORE_RUN_MIGRATIONS"] = "false",
            });
        });

        builder.ConfigureTestServices(services =>
        {
            foreach (var hosted in services.Where(d =>
                         d.ImplementationType == typeof(BookingOutboxDispatchWorker)).ToList())
                services.Remove(hosted);

            services.RemoveAll<DbContextOptions<BookingDbContext>>();
            services.RemoveAll<BookingDbContext>();

            var options = new DbContextOptionsBuilder<BookingDbContext>()
                .UseNpgsql(_postgres.GetConnectionString())
                .Options;

            services.AddScoped<BookingDbContext>(_ => new BookingDbContext(options));
            services.AddScoped<DbContextOptions<BookingDbContext>>(_ => options);

            services.RemoveAll<IUnitOfWork>();
            services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<BookingDbContext>());

            IdentityGrpcClientMock
                .Setup(c => c.GetUserSummaryAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((UserSummary?)null);
            IdentityGrpcClientMock
                .Setup(c => c.GetUsersSummariesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                    IdentityUsersRead.Ok(ids.Select(id => new UserSummary(
                        id.ToString(), "manager@example.com", "Test", "Manager", "Manager")).ToList()));
            services.RemoveAll<IIdentityGrpcClient>();
            services.AddSingleton<IIdentityGrpcClient>(_ => IdentityGrpcClientMock.Object);
            services.RemoveAll<ISupplierGrpcClient>();
            services.AddSingleton<ISupplierGrpcClient>(_ => SupplierGrpcClientMock.Object);

            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, jwt =>
            {
                jwt.TokenValidationParameters = new TokenValidationParameters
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
    }
}
