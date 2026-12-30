using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;
using TravelAgency.Identity.Infrastructure.Persistence;
using TravelAgency.Identity.Infrastructure.Seeding;
using TravelAgency.Identity.Infrastructure.Services;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.IntegrationTests.Migrations;

public class GrantShowcaseRightMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261225213946_AddPendingReturnAndQueueAudit";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("identity_showcase_grant")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private DbContextOptions<IdentityDbContext> _options = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .Options;
    }

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Tk2_GrantIsOnce_KeepsOtherCodes_SkipsNewManagers_AndDoesNotRestoreRevokedRight()
    {
        var grantedId = Guid.Parse("3f1c2a0e-7b4d-4e1a-9c2f-6a8b0d1e2f30");
        var freshId = Guid.Parse("4f1c2a0e-7b4d-4e1a-9c2f-6a8b0d1e2f31");

        await using (var db = new IdentityDbContext(_options))
        {
            NpgsqlConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync(PreviousMigration);

            await InsertUserAsync(db, grantedId, "manager-grant@example.com", "Manager");
            await InsertUserAsync(db, freshId, "manager-new@example.com", "Manager");
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO "ManagerRights" ("UserId", "CodesJson", "ShowcaseGrant")
                VALUES ({0}, {1}, TRUE), ({2}, {3}, FALSE)
                """,
                grantedId,
                """["others-clients","take-queue","manage-foreign-bookings"]""",
                freshId,
                """["site-settings"]""");

            await db.Database.MigrateAsync();
            await db.Database.MigrateAsync();
        }

        await using (var db = new IdentityDbContext(_options))
        {
            var granted = await db.ManagerRights.AsNoTracking().SingleAsync(row => row.UserId == grantedId);
            granted.ReadCodes().Should().Contain(ManagerRights.Showcase);
            granted.ReadCodes().Should().Contain(ManagerRights.OthersClients);
            granted.ReadCodes().Should().Contain(ManagerRights.TakeQueue);
            granted.ReadCodes().Should().Contain(ManagerRights.ManageForeignBookings);
            granted.ReadCodes().Count(code => code == ManagerRights.Showcase).Should().Be(1);
            granted.ShowcaseGrant.Should().BeTrue();

            var fresh = await db.ManagerRights.AsNoTracking().SingleAsync(row => row.UserId == freshId);
            fresh.ReadCodes().Should().Equal(ManagerRights.SiteSettings);
            fresh.ReadCodes().Should().NotContain(ManagerRights.Showcase);

            var tracked = await db.ManagerRights.SingleAsync(row => row.UserId == grantedId);
            tracked.ReplaceCodes([ManagerRights.OthersClients, ManagerRights.TakeQueue, ManagerRights.ManageForeignBookings]);
            await db.SaveChangesAsync();

            await db.Database.MigrateAsync();
            await IdentityDataSeeder.SeedAsync(
                db,
                new PasswordHasherService(),
                new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Seeding:TestUserPassword"] = "fixture-secret"
                }).Build(),
                NullLogger.Instance,
                CancellationToken.None);
        }

        await using (var db = new IdentityDbContext(_options))
        {
            var granted = await db.ManagerRights.AsNoTracking().SingleAsync(row => row.UserId == grantedId);
            granted.ReadCodes().Should().NotContain(ManagerRights.Showcase);
            granted.ReadCodes().Should().Contain(ManagerRights.OthersClients);
            granted.ShowcaseGrant.Should().BeTrue();
        }
    }

    private static async Task InsertUserAsync(IdentityDbContext db, Guid id, string email, string role)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "Users"
                ("Id", "Email", "PasswordHash", "FirstName", "LastName", "Role", "CreatedAt", "SessionVersion")
            VALUES
                ({0}, {1}, {2}, {3}, {4}, {5}, {6}, {7})
            """,
            id,
            email,
            "hash",
            "Имя",
            "Фамилия",
            role,
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            0L);
    }
}
