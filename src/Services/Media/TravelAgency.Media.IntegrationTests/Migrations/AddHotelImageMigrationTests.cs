using System.Data;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using TravelAgency.Media.Infrastructure.Persistence;

namespace TravelAgency.Media.IntegrationTests.Migrations;

public class AddHotelImageMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261225191412_AddChatAttachmentBound";
    private const string ThisMigration = "20270102093625_AddHotelImageMetadata";

    private static readonly Guid Existing = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaa01");
    private static readonly Guid Hotel = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaa02");

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("media_hotel_image")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Tk39_Migration_KeepsExistingFiles()
    {
        var options = Options();
        await using var db = new MediaDbContext(options);
        await db.Database.MigrateAsync(PreviousMigration);
        await InsertLegacyAsync(db);

        await db.Database.MigrateAsync(ThisMigration);

        var row = await ReadLegacyAsync(db);
        row.Purpose.Should().Be("tour-image");
        row.IsPublic.Should().BeTrue();
        row.OriginalFileName.Should().Be("cover.jpg");
        row.StorageKey.Should().Be("owner/cover.jpg");

        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();
        var loaded = await db.MediaFiles.SingleAsync(f => f.Id == Existing);
        loaded.Purpose.Should().Be("tour-image");
        loaded.IsPublic.Should().BeTrue();
        loaded.Source.Should().BeNull();
        loaded.License.Should().BeNull();
        loaded.Attribution.Should().BeNull();
        loaded.ContentHash.Should().BeNull();
    }

    [Fact]
    public async Task Tk40_Rollback_RemovesOnlyAddedColumns()
    {
        var options = Options();
        await using var db = new MediaDbContext(options);
        await db.Database.MigrateAsync();
        await InsertLegacyAsync(db);
        await InsertHotelAsync(db);

        await db.Database.MigrateAsync(PreviousMigration);

        var columns = await ColumnsAsync(db);
        columns.Should().NotContain("Source");
        columns.Should().NotContain("License");
        columns.Should().NotContain("Attribution");
        columns.Should().NotContain("ContentHash");

        var row = await ReadLegacyAsync(db);
        row.Purpose.Should().Be("tour-image");
        row.IsPublic.Should().BeTrue();
        row.OriginalFileName.Should().Be("cover.jpg");
    }

    private DbContextOptions<MediaDbContext> Options() =>
        new DbContextOptionsBuilder<MediaDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .Options;

    private static async Task InsertLegacyAsync(MediaDbContext db)
    {
        var uploadedAt = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "MediaFiles"
                ("Id", "OriginalFileName", "ContentType", "SizeBytes", "StorageKey", "OwnerId", "Status", "UploadedAt", "IsPublic", "Purpose")
            VALUES
                ({Existing}, {"cover.jpg"}, {"image/jpeg"}, {12}, {"owner/cover.jpg"}, {"owner-1"}, {"Active"}, {uploadedAt}, {true}, {"tour-image"})
            """);
    }

    private static async Task InsertHotelAsync(MediaDbContext db)
    {
        var uploadedAt = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "MediaFiles"
                ("Id", "OriginalFileName", "ContentType", "SizeBytes", "StorageKey", "OwnerId", "Status", "UploadedAt", "IsPublic", "Purpose",
                 "Source", "License", "Attribution", "ContentHash")
            VALUES
                ({Hotel}, {"hotel.jpg"}, {"image/jpeg"}, {24}, {"hotel/hotel.jpg"}, {"supplier"}, {"Active"}, {uploadedAt}, {true}, {"hotel-image"},
                 {"https://commons.wikimedia.org/wiki/File:Example.jpg"}, {"CC0 1.0"}, {""}, {"abc"})
            """);
    }

    private static async Task<LegacyRow> ReadLegacyAsync(MediaDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT "Purpose", "OriginalFileName", "StorageKey", "IsPublic"
            FROM "MediaFiles" WHERE "Id" = @id
            """;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "id";
        parameter.Value = Existing;
        command.Parameters.Add(parameter);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        return new LegacyRow(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3));
    }

    private static async Task<HashSet<string>> ColumnsAsync(MediaDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT column_name FROM information_schema.columns
            WHERE table_name = 'MediaFiles'
            """;
        var names = new HashSet<string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            names.Add(reader.GetString(0));
        return names;
    }

    private sealed record LegacyRow(string Purpose, string OriginalFileName, string StorageKey, bool IsPublic);
}
