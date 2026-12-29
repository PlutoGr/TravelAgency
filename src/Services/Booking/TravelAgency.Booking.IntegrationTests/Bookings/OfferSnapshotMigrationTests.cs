using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;
using TravelAgency.Booking.Infrastructure.Persistence;

namespace TravelAgency.Booking.IntegrationTests.Bookings;

public sealed class OfferSnapshotMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261225213932_ReturnManagerBookingsToQueue";
    private static readonly DateTime FixedAt = new(2026, 3, 10, 10, 0, 0, DateTimeKind.Utc);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_booking_offer_migration")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public async Task InitializeAsync() => await _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public async Task Tk1_Migration_KeepsTourBooking_AndAddsOfferSnapshotTable()
    {
        var connection = _postgres.GetConnectionString();
        await using var db = new BookingDbContext(
            new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(connection).Options);
        var migrator = db.Database.GetService<IMigrator>()
            ?? throw new InvalidOperationException("IMigrator is not available.");
        await migrator.MigrateAsync(PreviousMigration);

        var bookingId = Guid.NewGuid();
        var tourId = Guid.NewGuid();
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "Bookings"
                ("Id", "ClientId", "TourId", "Comment", "Status", "CreatedAt", "UpdatedAt", "AssignedManagerId", "AssignedAt")
            VALUES ({0}, {1}, {2}, NULL, 0, {3}, NULL, NULL, NULL)
            """,
            bookingId,
            Guid.NewGuid(),
            tourId,
            FixedAt);

        await db.Database.MigrateAsync();

        var kind = await Scalar(db, $"""SELECT "subject_kind" FROM "Bookings" WHERE "Id" = '{bookingId}'""");
        var storedTour = await Scalar(db, $"""SELECT "TourId" FROM "Bookings" WHERE "Id" = '{bookingId}'""");
        kind.Should().Be("tour");
        storedTour.Should().Be(tourId);

        var table = await Scalar(db,
            """
            SELECT COUNT(*) FROM information_schema.tables
            WHERE table_name = 'booking_offer_snapshots'
            """);
        Convert.ToInt32(table).Should().Be(1);

        var nullable = await Scalar(db,
            """
            SELECT is_nullable FROM information_schema.columns
            WHERE table_name = 'Bookings' AND column_name = 'TourId'
            """);
        nullable.Should().Be("YES");
    }

    private static async Task<object?> Scalar(BookingDbContext db, string sql)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }
}
