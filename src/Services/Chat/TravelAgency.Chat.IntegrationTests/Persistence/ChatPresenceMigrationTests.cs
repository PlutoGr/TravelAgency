using System.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;
using TravelAgency.Chat.Infrastructure.Persistence;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Persistence;

/// <summary>ТК-22: колонка признака сотрудника добавляется со значением «нет», старые строки целы.</summary>
public sealed class ChatPresenceMigrationTests : IAsyncLifetime
{
    private const string ConversationModel = "20261214105653_ChatConversationModel";
    private static readonly DateTime ExistingVisit = new(2026, 2, 2, 8, 30, 0, DateTimeKind.Utc);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("travel_chat_presence_migration")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Tk22_StaffFlag_DefaultsToFalse_AndKeepsExistingRows()
    {
        var userId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var options = new DbContextOptionsBuilder<ChatDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .Options;

        await using var db = new ChatDbContext(options);
        var migrator = db.Database.GetService<IMigrator>()
            ?? throw new InvalidOperationException("IMigrator is not available.");
        await migrator.MigrateAsync(ConversationModel);

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO chat_presence (user_id, last_seen_at)
            VALUES ({userId}, {ExistingVisit})
            """);

        await db.Database.MigrateAsync();

        (await ScalarLong(db, "SELECT COUNT(*) FROM chat_presence")).Should().Be(1);
        (await ScalarBool(db, $"SELECT is_staff FROM chat_presence WHERE user_id = '{userId}'")).Should().BeFalse();
        var stored = await Scalar(db, $"SELECT last_seen_at FROM chat_presence WHERE user_id = '{userId}'");
        stored.Should().BeOfType<DateTime>();
        var seen = (DateTime)stored;
        var utc = seen.Kind == DateTimeKind.Utc ? seen : DateTime.SpecifyKind(seen, DateTimeKind.Utc);
        utc.Should().Be(ExistingVisit);
        (await ScalarString(db, NullableSql())).Should().Be("NO");
    }

    private static string NullableSql() =>
        """
        SELECT is_nullable
        FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'chat_presence' AND column_name = 'is_staff'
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
