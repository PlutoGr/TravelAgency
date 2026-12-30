using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using TravelAgency.Identity.Infrastructure.Persistence;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.IntegrationTests.Migrations;

public class AddManagerRightsMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261202090415_AddManagerTripPhotos";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("identity_rights")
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
    public async Task Up_GivesExistingManagersRights134AndShowcaseGrant_AndDoesNotRewriteOnRepeat()
    {
        var managerId = Guid.Parse("3f1c2a0e-7b4d-4e1a-9c2f-6a8b0d1e2f30");
        var adminId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var clientId = Guid.Parse("bbbbbbbb-cccc-dddd-eeee-ffffffffffff");

        await using (var db = new IdentityDbContext(_options))
        {
            NpgsqlConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync(PreviousMigration);

            await InsertUserAsync(db, managerId, "manager-live@example.com", "Manager");
            await InsertUserAsync(db, adminId, "admin-live@example.com", "Admin");
            await InsertUserAsync(db, clientId, "client-live@example.com", "Client");

            await db.Database.MigrateAsync();
        }

        await using (var db = new IdentityDbContext(_options))
        {
            var manager = await db.ManagerRights.AsNoTracking().SingleAsync(row => row.UserId == managerId);
            manager.ReadCodes().Should().Equal(
            [
                .. ManagerRights.ExistingManagers,
                ManagerRights.Showcase
            ]);
            manager.ShowcaseGrant.Should().BeTrue();
            (await db.ManagerRights.CountAsync(row => row.UserId == adminId)).Should().Be(0);
            (await db.ManagerRights.CountAsync(row => row.UserId == clientId)).Should().Be(0);

            manager = await db.ManagerRights.SingleAsync(row => row.UserId == managerId);
            manager.ReplaceCodes([ManagerRights.SiteSettings]);
            await db.SaveChangesAsync();

            await db.Database.ExecuteSqlRawAsync(ManagerRightsMigrationSql.BackfillExistingManagers);
            await db.Database.MigrateAsync();
        }

        await using (var db = new IdentityDbContext(_options))
        {
            var manager = await db.ManagerRights.AsNoTracking().SingleAsync(row => row.UserId == managerId);
            manager.ReadCodes().Should().Equal(ManagerRights.SiteSettings);
            manager.ShowcaseGrant.Should().BeTrue();
            (await db.ManagerRights.CountAsync()).Should().Be(1);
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
