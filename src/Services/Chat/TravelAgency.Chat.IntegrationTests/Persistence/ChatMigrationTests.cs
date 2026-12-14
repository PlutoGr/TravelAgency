using System.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;
using TravelAgency.Chat.Infrastructure.Persistence;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Persistence;

/// <summary>ТК-1: миграция удаляет старые сообщения и требует conversation_id и seq.</summary>
public sealed class ChatMigrationTests : IAsyncLifetime
{
    private const string InitialMigration = "20250314120000_InitialChat";
    private static readonly DateTime LegacyCreatedAt = new(2024, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_chat_migration")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Tk1_Migration_DeletesOldMessages_AndRequiresConversationAndSeq()
    {
        var options = new DbContextOptionsBuilder<ChatDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .Options;

        await using var db = new ChatDbContext(options);
        var migrator = db.Database.GetService<IMigrator>()
            ?? throw new InvalidOperationException("IMigrator is not available.");
        await migrator.MigrateAsync(InitialMigration);

        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO chat_messages (id, booking_id, sender_id, sender_name, sender_role, text, attachments, created_at)
            VALUES ({0}, {1}, {2}, {3}, {4}, {5}, NULL, {6}),
                   ({7}, {8}, {9}, {10}, {11}, {12}, NULL, {13})
            """,
            firstId,
            Guid.NewGuid(),
            "legacy-1",
            "Клиент",
            0,
            "старое-1",
            LegacyCreatedAt,
            secondId,
            Guid.NewGuid(),
            "legacy-2",
            "Менеджер",
            1,
            "старое-2",
            LegacyCreatedAt);

        (await ScalarLong(db, "SELECT COUNT(*) FROM chat_messages")).Should().Be(2);

        await db.Database.MigrateAsync();

        (await ScalarLong(db, "SELECT COUNT(*) FROM chat_messages")).Should().Be(0);
        (await ScalarLong(db, $"SELECT COUNT(*) FROM chat_messages WHERE id IN ('{firstId}', '{secondId}')")).Should().Be(0);
        (await ScalarBool(db, "SELECT to_regclass('public.chat_conversations') IS NOT NULL")).Should().BeTrue();
        (await ScalarBool(db, "SELECT to_regclass('public.chat_presence') IS NOT NULL")).Should().BeTrue();
        (await ScalarString(db, NullableSql("conversation_id"))).Should().Be("NO");
        (await ScalarString(db, NullableSql("seq"))).Should().Be("NO");
    }

    private static string NullableSql(string column) =>
        $"""
        SELECT is_nullable
        FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'chat_messages' AND column_name = '{column}'
        """;

    private static async Task<long> ScalarLong(ChatDbContext db, string sql) =>
        Convert.ToInt64(await Scalar(db, sql));

    private static async Task<bool> ScalarBool(ChatDbContext db, string sql) =>
        Convert.ToBoolean(await Scalar(db, sql));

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
