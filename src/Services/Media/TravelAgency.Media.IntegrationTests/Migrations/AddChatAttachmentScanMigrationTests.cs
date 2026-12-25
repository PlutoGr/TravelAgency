using System.Data;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using TravelAgency.Media.Infrastructure.Persistence;

namespace TravelAgency.Media.IntegrationTests.Migrations;

public class AddChatAttachmentScanMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261019074642_ClearNonTourImagePublicFlag";
    private const string ThisMigration = "20261215064944_AddChatAttachmentScan";

    private static readonly Guid GeneralFile = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("media_chat_scan")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Tk30_ExistingFile_KeepsOldColumns_AndNewScanFieldsStayEmpty()
    {
        var options = new DbContextOptionsBuilder<MediaDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .Options;

        await using var db = new MediaDbContext(options);
        await db.Database.MigrateAsync(PreviousMigration);

        var uploadedAt = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "MediaFiles"
                ("Id", "OriginalFileName", "ContentType", "SizeBytes", "StorageKey", "OwnerId", "Status", "UploadedAt", "IsPublic", "Purpose")
            VALUES
                ({GeneralFile}, {"booking.pdf"}, {"application/pdf"}, {12}, {"keys/booking.pdf"}, {"owner-1"}, {"Active"}, {uploadedAt}, {false}, {"general"})
            """);

        await db.Database.MigrateAsync(ThisMigration);

        var row = await ReadAsync(db);
        row.Purpose.Should().Be("general");
        row.OriginalFileName.Should().Be("booking.pdf");
        row.StorageKey.Should().Be("keys/booking.pdf");
        row.IsPublic.Should().BeFalse();
        row.ContentType.Should().Be("application/pdf");
        row.SizeBytes.Should().Be(12);
        row.ScanStatus.Should().BeNull();
        row.ChatClientId.Should().BeNull();
        row.LastScanAttemptAt.Should().BeNull();
        row.ScanAttemptCount.Should().Be(0);

        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();
        var loaded = await db.MediaFiles.SingleAsync(file => file.Id == GeneralFile);
        loaded.Purpose.Should().Be("general");
        loaded.StorageKey.Should().Be("keys/booking.pdf");
        loaded.IsPublic.Should().BeFalse();
        loaded.ScanStatus.Should().BeNull();
        loaded.ChatClientId.Should().BeNull();
        loaded.ScanAttemptCount.Should().Be(0);
        loaded.ChatAsFile.Should().BeFalse();
    }

    private static async Task<StoredRow> ReadAsync(MediaDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened)
            await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT "Purpose", "OriginalFileName", "StorageKey", "IsPublic", "ContentType", "SizeBytes",
                       "ScanStatus", "ChatClientId", "LastScanAttemptAt", "ScanAttemptCount"
                FROM "MediaFiles"
                WHERE "Id" = @id
                """;
            var id = command.CreateParameter();
            id.ParameterName = "id";
            id.Value = GeneralFile;
            command.Parameters.Add(id);
            await using var reader = await command.ExecuteReaderAsync();
            (await reader.ReadAsync()).Should().BeTrue();
            return new StoredRow(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetBoolean(3),
                reader.GetString(4),
                reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetGuid(7),
                reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8),
                reader.GetInt32(9));
        }
        finally
        {
            if (opened)
                await connection.CloseAsync();
        }
    }

    private sealed record StoredRow(
        string Purpose,
        string OriginalFileName,
        string StorageKey,
        bool IsPublic,
        string ContentType,
        long SizeBytes,
        string? ScanStatus,
        Guid? ChatClientId,
        DateTimeOffset? LastScanAttemptAt,
        int ScanAttemptCount);
}
