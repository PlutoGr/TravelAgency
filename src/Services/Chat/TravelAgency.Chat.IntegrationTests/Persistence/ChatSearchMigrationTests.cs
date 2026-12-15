using System.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;
using TravelAgency.Chat.Infrastructure.Persistence;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Persistence;

/// <summary>ТК-45: расширение, индексы и поиск старых сообщений без пересохранения, откат не трогает данные.</summary>
public sealed class ChatSearchMigrationTests : IAsyncLifetime
{
    private const string BeforeSearch = "20261214194212_AddSystemMessageEvent";
    private static readonly DateTime CreatedAt = new(2026, 4, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .WithDatabase("travel_chat_search")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Tk45_Migration_IndexesOldMessages_AndDownKeepsData()
    {
        var options = new DbContextOptionsBuilder<ChatDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .Options;

        await using var db = new ChatDbContext(options);
        (await ScalarLong(db, "SELECT COUNT(*) FROM pg_available_extensions WHERE name = 'pg_trgm'")).Should().Be(1);

        var migrator = db.Database.GetService<IMigrator>()
            ?? throw new InvalidOperationException("IMigrator is not available.");
        await migrator.MigrateAsync(BeforeSearch);

        var conversationId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        var textId = Guid.NewGuid();
        var fileId = Guid.NewGuid();
        var gluedId = Guid.NewGuid();
        const string fileJson =
            """[{"mediaId":"30000000-0000-0000-0000-000000000001","fileName":"паспорт.pdf","sizeBytes":4,"contentType":"application/pdf","kind":"file"}]""";
        const string gluedJson =
            """[{"mediaId":"30000000-0000-0000-0000-000000000002","fileName":"def.pdf","sizeBytes":4,"contentType":"application/pdf","kind":"file"}]""";

        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO chat_conversations (id, client_id, client_name)
            VALUES ({0}, {1}, {2})
            """,
            conversationId,
            clientId,
            "Старый клиент");
        await InsertMessage(db, textId, conversationId, 1, "старый договор", null);
        await InsertMessage(db, fileId, conversationId, 2, "", fileJson);
        await InsertMessage(db, gluedId, conversationId, 3, "abc", gluedJson);

        await db.Database.MigrateAsync();

        (await ScalarLong(db, "SELECT COUNT(*) FROM pg_extension WHERE extname = 'pg_trgm'")).Should().Be(1);
        (await ScalarLong(db, GinIndexCountSql)).Should().Be(3);
        (await ScalarString(db, GeneratedSql)).Should().Be("s");
        (await ScalarLong(db, "SELECT COUNT(*) FROM chat_messages WHERE search_document ILIKE '%договор%' ESCAPE '\\'")).Should().Be(1);
        (await ScalarLong(db, "SELECT COUNT(*) FROM chat_messages WHERE search_document ILIKE '%паспорт%' ESCAPE '\\'")).Should().Be(1);
        (await ScalarLong(db, "SELECT COUNT(*) FROM chat_messages WHERE search_document ILIKE '%def%' ESCAPE '\\'")).Should().Be(1);
        (await ScalarLong(db, "SELECT COUNT(*) FROM chat_messages WHERE search_document ILIKE '%c def%' ESCAPE '\\'")).Should().Be(0);

        var beforeDown = await MessageSnapshot(db);
        await migrator.MigrateAsync(BeforeSearch);

        (await MessageSnapshot(db)).Should().Equal(beforeDown);
        (await ScalarLong(db, "SELECT COUNT(*) FROM chat_messages")).Should().Be(3);
        (await ScalarLong(db, GinIndexCountSql)).Should().Be(0);
        (await ScalarLong(
            db,
            "SELECT COUNT(*) FROM information_schema.columns WHERE table_name = 'chat_messages' AND column_name = 'search_document'"))
            .Should().Be(0);
    }

    private static async Task InsertMessage(
        ChatDbContext db,
        Guid id,
        Guid conversationId,
        int seq,
        string text,
        string? attachments)
    {
        if (attachments is null)
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO chat_messages
                    (id, conversation_id, seq, sender_id, sender_name, sender_role, text, attachments, created_at)
                VALUES ({0}, {1}, {2}, {3}, {4}, {5}, {6}, NULL, {7})
                """,
                id,
                conversationId,
                seq,
                "legacy",
                "Клиент",
                0,
                text,
                CreatedAt);
            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO chat_messages
                (id, conversation_id, seq, sender_id, sender_name, sender_role, text, attachments, created_at)
            VALUES ({0}, {1}, {2}, {3}, {4}, {5}, {6}, CAST({7} AS jsonb), {8})
            """,
            id,
            conversationId,
            seq,
            "legacy",
            "Клиент",
            0,
            text,
            attachments,
            CreatedAt);
    }

    private const string GinIndexCountSql =
        """
        SELECT COUNT(*) FROM pg_indexes
        WHERE schemaname = 'public' AND indexdef ILIKE '%gin_trgm_ops%'
        """;

    private const string GeneratedSql =
        """
        SELECT a.attgenerated::text
        FROM pg_attribute a
        JOIN pg_class c ON c.oid = a.attrelid
        WHERE c.relname = 'chat_messages' AND a.attname = 'search_document' AND NOT a.attisdropped
        """;

    private static async Task<string[]> MessageSnapshot(ChatDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT seq::text || '|' || text || '|' || coalesce(attachments::text, '')
            FROM chat_messages
            ORDER BY seq
            """;
        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            rows.Add(reader.GetString(0));
        return rows.ToArray();
    }

    private static async Task<long> ScalarLong(ChatDbContext db, string sql) =>
        Convert.ToInt64(await Scalar(db, sql));

    private static async Task<string> ScalarString(ChatDbContext db, string sql) =>
        Convert.ToString(await Scalar(db, sql)) ?? string.Empty;

    private static async Task<object> Scalar(ChatDbContext db, string sql)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var result = await command.ExecuteScalarAsync();
        return result ?? throw new InvalidOperationException("SQL scalar returned null.");
    }
}
