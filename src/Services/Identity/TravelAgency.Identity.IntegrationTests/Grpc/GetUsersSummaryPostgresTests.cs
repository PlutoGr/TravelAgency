using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Testcontainers.PostgreSql;
using TravelAgency.Contracts.Grpc.Identity;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Infrastructure.GrpcServices;
using TravelAgency.Identity.Infrastructure.Persistence;
using TravelAgency.Identity.Infrastructure.Repositories;

namespace TravelAgency.Identity.IntegrationTests.Grpc;

public sealed class GetUsersSummaryPostgresTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithDatabase("identity_users_summary")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private readonly CommandCounter _commands = new();
    private DbContextOptions<IdentityDbContext> _options = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .AddInterceptors(_commands)
            .Options;

        await using var db = new IdentityDbContext(_options);
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Tk1_GetUsersSummary_ReturnsSameFieldsAndSkipsUnknown()
    {
        var avatarId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var client1 = User.Create("k1@example.com", "hash", "Анна", "Петрова", "+79990001122", UserRole.Client);
        var client2 = User.Create("k2@example.com", "hash", "Борис", "Орлов", "+79990001123", UserRole.Client);
        var manager = User.Create("m1@example.com", "hash", "Ольга", "Смирнова", "+79990001124", UserRole.Manager);
        manager.SetAvatar(avatarId);
        await SaveAsync(client1, client2, manager);

        var unknown = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        _commands.Readers = 0;
        await using var db = new IdentityDbContext(_options);
        var service = new IdentityGrpcService(new UserRepository(db));
        var batch = await service.GetUsersSummary(
            new GetUsersSummaryRequest
            {
                UserIds = { client1.Id.ToString(), manager.Id.ToString(), unknown.ToString() }
            },
            new SilentCall());

        _commands.Readers.Should().Be(1);
        batch.Users.Select(user => user.UserId).Should().BeEquivalentTo(client1.Id.ToString(), manager.Id.ToString());

        Same(UserOf(batch, client1.Id), await service.GetUserSummary(Request(client1.Id), new SilentCall()));
        Same(UserOf(batch, manager.Id), await service.GetUserSummary(Request(manager.Id), new SilentCall()));
        batch.ToString().Should().NotContain("+79990001122");
        batch.ToString().Should().NotContain("+79990001124");
    }

    [Fact]
    public async Task Tk2_GetUsersSummary_EmptyInvalidTooManyAndDuplicates()
    {
        var client = User.Create("once@example.com", "hash", "Анна", "Петрова", null, UserRole.Client);
        await SaveAsync(client);

        await using var db = new IdentityDbContext(_options);
        var service = new IdentityGrpcService(new UserRepository(db));
        var context = new SilentCall();

        _commands.Readers = 0;
        var empty = await service.GetUsersSummary(new GetUsersSummaryRequest(), context);
        empty.Users.Should().BeEmpty();
        _commands.Readers.Should().Be(0);

        _commands.Readers = 0;
        var invalid = async () => await service.GetUsersSummary(
            new GetUsersSummaryRequest { UserIds = { client.Id.ToString(), "not-a-guid" } },
            context);
        (await invalid.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.InvalidArgument);
        _commands.Readers.Should().Be(0);

        _commands.Readers = 0;
        var tooMany = new GetUsersSummaryRequest();
        tooMany.UserIds.AddRange(Enumerable.Range(0, 101).Select(_ => Guid.NewGuid().ToString()));
        var overflow = async () => await service.GetUsersSummary(tooMany, context);
        (await overflow.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.InvalidArgument);
        _commands.Readers.Should().Be(0);

        _commands.Readers = 0;
        var repeated = await service.GetUsersSummary(
            new GetUsersSummaryRequest { UserIds = { client.Id.ToString(), client.Id.ToString() } },
            context);
        repeated.Users.Should().ContainSingle();
        repeated.Users[0].UserId.Should().Be(client.Id.ToString());
        repeated.Users[0].DisplayName.Should().Be("Анна Петрова");
        _commands.Readers.Should().Be(1);
    }

    private async Task SaveAsync(params User[] users)
    {
        await using var db = new IdentityDbContext(_options);
        db.Users.AddRange(users);
        await db.SaveChangesAsync();
    }

    private static GetUserSummaryRequest Request(Guid userId) => new() { UserId = userId.ToString() };

    private static UserSummaryResponse UserOf(GetUsersSummaryResponse batch, Guid userId) =>
        batch.Users.Should().ContainSingle(user => user.UserId == userId.ToString()).Which;

    private static void Same(UserSummaryResponse batch, UserSummaryResponse single)
    {
        batch.UserId.Should().Be(single.UserId);
        batch.Email.Should().Be(single.Email);
        batch.FirstName.Should().Be(single.FirstName);
        batch.LastName.Should().Be(single.LastName);
        batch.Role.Should().Be(single.Role);
        batch.AvatarUrl.Should().Be(single.AvatarUrl);
        batch.DisplayName.Should().Be(single.DisplayName);
        batch.IsBlocked.Should().Be(single.IsBlocked);
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Readers { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Readers++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class SilentCall : ServerCallContext
    {
        protected override string MethodCore => string.Empty;
        protected override string HostCore => string.Empty;
        protected override string PeerCore => string.Empty;
        protected override DateTime DeadlineCore => DateTime.MaxValue;
        protected override Metadata RequestHeadersCore => [];
        protected override CancellationToken CancellationTokenCore => CancellationToken.None;
        protected override Metadata ResponseTrailersCore => [];
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore => new(null, new Dictionary<string, List<AuthProperty>>());

        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) =>
            throw new NotSupportedException();

        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }
}
