using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using Testcontainers.PostgreSql;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.DTOs.Requests;
using TravelAgency.Booking.Application.Features.Bookings;
using TravelAgency.Booking.Application.Features.Bookings.Commands.CreateBooking;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Infrastructure.Outbox;
using TravelAgency.Booking.Infrastructure.Persistence;
using TravelAgency.Booking.Infrastructure.Repositories;
using TravelAgency.Booking.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Booking.IntegrationTests.Bookings;

public sealed class BookingCreatedOutboxTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261102165250_AddClientNotes";
    private static readonly DateTime FixedAt = new(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_booking_created")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private BookingCreatedFactory? _factory;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _factory = new BookingCreatedFactory(_postgres.GetConnectionString());
        using var client = _factory.CreateClient();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
            await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task Tk3_Create_StoresSnapshotAndPendingEvent_InOneTransaction()
    {
        var clientId = Guid.NewGuid();
        var offerId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        using var http = _factory!.CreateClient();
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(clientId, AppRoles.Client));

        var created = await http.PostAsJsonAsync("/bookings", new
        {
            offerId,
            party = new { adults = 2, childAges = Array.Empty<int>() }
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var booking = await db.Bookings.Include(item => item.OfferSnapshot).SingleAsync(item => item.ClientId == clientId);
        booking.OfferSnapshot.Should().NotBeNull();
        booking.OfferSnapshot!.PublicJson.Should().Contain("Отель TR 1");
        booking.OfferSnapshot.PublicJson.Should().Contain("\"nights\":7");

        var events = await db.OutboxMessages.Where(item => item.EventType == BookingCreatedPayload.EventType).ToListAsync();
        var pending = events.Single(item => BookingCreatedPayload.Read(item.Payload).BookingId == booking.Id);
        pending.Status.Should().Be(OutboxMessageStatus.Pending);
        var body = BookingCreatedPayload.Read(pending.Payload);
        body.ClientId.Should().Be(clientId);
        body.TourTitle.Should().Be("Отель TR 1");
        body.DurationDays.Should().Be(7);
        body.CreatedAt.Should().BeCloseTo(booking.CreatedAt, TimeSpan.FromTicks(10));
    }

    [Fact]
    public async Task Tk3_SaveFailure_LeavesNeitherBookingNorEvent()
    {
        var clientId = Guid.NewGuid();
        var offerId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .AddInterceptors(new ThrowOnSave())
            .Options;
        await using var db = new BookingDbContext(options);
        var supplier = new Mock<ISupplierGrpcClient>();
        supplier
            .Setup(item => item.GetOfferSnapshotAsync(
                offerId, true, It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OfferSnapshotResult.Ok(new OfferSnapshotData(
                1, offerId,
                new OfferHotelData(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Отель TR 1", "Турция", "Анталья", 5),
                "Москва", new DateOnly(2026, 3, 24), new DateOnly(2026, 3, 31), 7, 2, [],
                "Стандарт", "AI", "Всё включено", true, [], "91000", null, null, [],
                "available", "available", true, true, "2026-03-10T10:00:00.0000000Z", "2026-03-10T10:00:00.0000000Z",
                new OfferStaffData("scenario", "Сценарий поиска", "OP1", "Оператор Альфа", "ref-op1-a", null))));
        var handler = new CreateBookingCommandHandler(
            new FixedUser(clientId),
            new BookingRepository(db),
            supplier.Object,
            new OutboxMessageRepository(db),
            db,
            new Mock<IIdentityGrpcClient>().Object);

        var act = async () => await handler.Handle(
            new CreateBookingCommand(new CreateBookingRequest(
                OfferId: offerId, Party: new BookingPartyRequest(2, []))),
            CancellationToken.None);

        await act.Should().ThrowAsync<IOException>();

        await using var check = new BookingDbContext(
            new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);
        (await check.Bookings.CountAsync(item => item.ClientId == clientId)).Should().Be(0);
        (await check.OutboxMessages.CountAsync(item => item.Payload.Contains(clientId.ToString()))).Should().Be(0);
    }

    [Fact]
    public async Task Tk4_Migration_ClosesOldBookingCreated_AndLeavesSnapshotEmpty()
    {
        var database = "travel_booking_migration_" + Guid.NewGuid().ToString("N");
        await using (var admin = new Npgsql.NpgsqlConnection(_postgres.GetConnectionString()))
        {
            await admin.OpenAsync();
            await using var command = admin.CreateCommand();
            command.CommandText = $"CREATE DATABASE \"{database}\"";
            await command.ExecuteNonQueryAsync();
        }
        var connection = ConnectionFor(database);

        await using (var db = new BookingDbContext(Options(connection)))
        {
            var migrator = db.Database.GetService<IMigrator>()
                ?? throw new InvalidOperationException("IMigrator is not available.");
            await migrator.MigrateAsync(PreviousMigration);

            var bookingId = Guid.NewGuid();
            var createdId = Guid.NewGuid();
            var assignedId = Guid.NewGuid();
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO "Bookings"
                    ("Id", "ClientId", "TourId", "Comment", "Status", "CreatedAt", "UpdatedAt", "AssignedManagerId", "AssignedAt")
                VALUES ({0}, {1}, {2}, NULL, 0, {3}, NULL, NULL, NULL)
                """,
                bookingId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                FixedAt);
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO "OutboxMessages" ("Id", "EventType", "Payload", "Status", "CreatedAt", "ProcessedAt")
                VALUES ({0}, {1}, {2}, 0, {3}, NULL)
                """,
                createdId,
                "BookingCreated",
                "{}",
                FixedAt);
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO "OutboxMessages" ("Id", "EventType", "Payload", "Status", "CreatedAt", "ProcessedAt")
                VALUES ({0}, {1}, {2}, 0, {3}, NULL)
                """,
                assignedId,
                "BookingManagerAssigned",
                "{}",
                FixedAt);

            await db.Database.MigrateAsync();

            var createdStatus = await ScalarInt(db, $"SELECT \"Status\" FROM \"OutboxMessages\" WHERE \"Id\" = '{createdId}'");
            var assignedStatus = await ScalarInt(db, $"SELECT \"Status\" FROM \"OutboxMessages\" WHERE \"Id\" = '{assignedId}'");
            var title = await Scalar(db, $"SELECT \"TourTitleSnapshot\" FROM \"Bookings\" WHERE \"Id\" = '{bookingId}'");
            var days = await Scalar(db, $"SELECT \"TourDurationDaysSnapshot\" FROM \"Bookings\" WHERE \"Id\" = '{bookingId}'");
            createdStatus.Should().Be(1);
            assignedStatus.Should().Be(0);
            (title is DBNull or null).Should().BeTrue();
            (days is DBNull or null).Should().BeTrue();
        }
    }

    [Fact]
    public async Task Tk13_Repository_DoesNotReadOtherEventTypes()
    {
        await using var db = new BookingDbContext(Options(_postgres.GetConnectionString()));
        var other = OutboxMessage.Create("BookingManagerAssigned", """{"managerId":"x"}""", FixedAt);
        var created = OutboxMessage.Create(
            "BookingCreated",
            """{"bookingId":"11111111-2222-3333-4444-555555555555","clientId":"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee","tourId":"99999999-8888-7777-6666-555555555555","tourTitle":"Анталья, 7 ночей","durationDays":7,"createdAt":"2024-01-15T12:00:00.0000000Z"}""",
            FixedAt.AddMinutes(1));
        db.OutboxMessages.AddRange(other, created);
        await db.SaveChangesAsync();

        var repository = new OutboxMessageRepository(db);
        var page = await repository.GetPendingByTypesAsync(["BookingCreated"], 20);

        page.Should().Contain(item => item.Id == created.Id);
        page.Should().NotContain(item => item.Id == other.Id);
        var storedOther = await db.OutboxMessages.AsNoTracking().SingleAsync(item => item.Id == other.Id);
        storedOther.Status.Should().Be(OutboxMessageStatus.Pending);
        storedOther.AttemptCount.Should().Be(0);
    }

    private string ConnectionFor(string database)
    {
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            Database = database
        };
        return builder.ConnectionString;
    }

    private static DbContextOptions<BookingDbContext> Options(string connection) =>
        new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(connection).Options;

    private static async Task<int> ScalarInt(BookingDbContext db, string sql) =>
        Convert.ToInt32(await Scalar(db, sql));

    private static async Task<object?> Scalar(BookingDbContext db, string sql)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private sealed class ThrowOnSave : SaveChangesInterceptor
    {
        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result) =>
            throw new IOException("Сохранение не удалось.");

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            throw new IOException("Сохранение не удалось.");
    }

    private sealed class FixedUser(Guid userId) : ICurrentUserService
    {
        public Guid UserId => userId;
        public string Role => AppRoles.Client;
        public bool IsAuthenticated => true;
        public string Email => string.Empty;
        public string DisplayName => "Клиент";
        public IReadOnlyList<string> Rights => [];
    }

    private sealed class BookingCreatedFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:BookingDb", connectionString);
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
                    ["ConnectionStrings:BookingDb"] = connectionString,
                    ["GrpcSettings:InternalServiceToken"] = "test-internal-token",
                    ["ASPNETCORE_RUN_MIGRATIONS"] = "false",
                });
            });
            builder.ConfigureTestServices(services =>
            {
                foreach (var hosted in services.Where(item =>
                             item.ImplementationType == typeof(BookingOutboxDispatchWorker)).ToList())
                    services.Remove(hosted);

                services.RemoveAll<DbContextOptions<BookingDbContext>>();
                services.RemoveAll<BookingDbContext>();
                var options = new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(connectionString).Options;
                services.AddScoped(_ => new BookingDbContext(options));
                services.AddScoped(_ => options);
                services.RemoveAll<IUnitOfWork>();
                services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<BookingDbContext>());

                var supplier = new Mock<ISupplierGrpcClient>();
                supplier
                    .Setup(item => item.GetOfferSnapshotAsync(
                        It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync((Guid offerId, bool _, int adults, IReadOnlyList<int> childAges, CancellationToken _) =>
                        OfferSnapshotResult.Ok(new OfferSnapshotData(
                            1, offerId,
                            new OfferHotelData(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Отель TR 1", "Турция", "Анталья", 5),
                            "Москва", new DateOnly(2026, 3, 24), new DateOnly(2026, 3, 31), 7, adults, childAges,
                            "Стандарт", "AI", "Всё включено", true, [], "91000", null, null, [],
                            "available", "available", true, true, "2026-03-10T10:00:00.0000000Z", "2026-03-10T10:00:00.0000000Z",
                            new OfferStaffData("scenario", "Сценарий поиска", "OP1", "Оператор Альфа", "ref-op1-a", null))));
                services.RemoveAll<ISupplierGrpcClient>();
                services.AddSingleton(supplier.Object);

                var identity = new Mock<IIdentityGrpcClient>();
                identity
                    .Setup(item => item.GetUserSummaryAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync((UserSummary?)null);
                services.RemoveAll<IIdentityGrpcClient>();
                services.AddSingleton(identity.Object);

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
}
