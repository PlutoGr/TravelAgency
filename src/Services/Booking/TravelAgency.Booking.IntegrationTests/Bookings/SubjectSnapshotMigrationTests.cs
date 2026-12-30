using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;
using TravelAgency.Booking.Infrastructure.Persistence;

namespace TravelAgency.Booking.IntegrationTests.Bookings;

public sealed class SubjectSnapshotMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261229104024_AddBookingOfferSnapshot";
    private static readonly DateTime FixedAt = new(2026, 3, 10, 10, 0, 0, DateTimeKind.Utc);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_booking_subject_migration")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public async Task InitializeAsync() => await _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public async Task Tk14_Migration_AddsSubjectSnapshots_AndKeepsTourFavorites()
    {
        var connection = _postgres.GetConnectionString();
        await using var db = new BookingDbContext(
            new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(connection).Options);
        var migrator = db.Database.GetService<IMigrator>()
            ?? throw new InvalidOperationException("IMigrator is not available.");
        await migrator.MigrateAsync(PreviousMigration);

        var userId = Guid.NewGuid();
        var tourId = Guid.NewGuid();
        var favoriteId = Guid.NewGuid();
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "Favorites" ("Id", "UserId", "TourId", "AddedAt")
            VALUES ({0}, {1}, {2}, {3})
            """,
            favoriteId,
            userId,
            tourId,
            FixedAt);

        await db.Database.MigrateAsync();

        var table = await Scalar(db,
            """
            SELECT COUNT(*) FROM information_schema.tables
            WHERE table_name = 'booking_subject_snapshots'
            """);
        Convert.ToInt32(table).Should().Be(1);

        var keptTour = await Scalar(db, $"""SELECT "TourId" FROM "Favorites" WHERE "Id" = '{favoriteId}'""");
        keptTour.Should().Be(tourId);
        var hotel = await Scalar(db, $"""SELECT "HotelId" FROM "Favorites" WHERE "Id" = '{favoriteId}'""");
        hotel.Should().Be(DBNull.Value);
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
