using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.DTOs.Requests;
using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Domain.Models;
using TravelAgency.Booking.Infrastructure.GrpcServices;
using TravelAgency.Booking.Infrastructure.Persistence;
using TravelAgency.Booking.IntegrationTests.Bookings;
using TravelAgency.Booking.IntegrationTests.Helpers;
using TravelAgency.Contracts.Grpc.Booking;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Booking.IntegrationTests.Grpc;

[Collection(BookingPostgresCollection.Name)]
public class BookingConversationGrpcTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ProposalUtcWebApplicationFactory _factory;

    public BookingConversationGrpcTests(ProposalUtcWebApplicationFactory factory) => _factory = factory;

    [Fact]
    public async Task Tk37_ListManagerClientIds_AnyStatusWithoutDuplicates_AndFollowsTransfer()
    {
        var clientRepeat = Guid.NewGuid();
        var clientCancelled = Guid.NewGuid();
        var clientOther = Guid.NewGuid();
        var clientTransfer = Guid.NewGuid();
        var clientQueue = Guid.NewGuid();
        var manager1 = Guid.NewGuid();
        var manager2 = Guid.NewGuid();
        StubManager(manager2);

        await TakenBooking(clientRepeat, manager1);
        await TakenBooking(clientRepeat, manager1);
        var cancelled = await TakenBooking(clientCancelled, manager1);
        await Cancel(cancelled, manager1);
        await TakenBooking(clientOther, manager2);
        var moving = await TakenBooking(clientTransfer, manager1);
        await CreateOnly(clientQueue);

        await using var scope = _factory.Services.CreateAsyncScope();
        var grpc = CreateGrpc(scope.ServiceProvider);
        var context = new TestServerCallContext();

        var before = await ClientIds(grpc, context, manager1);
        before.Should().Contain(clientRepeat);
        before.Count(id => id == clientRepeat).Should().Be(1);
        before.Should().Contain(clientCancelled);
        before.Should().Contain(clientTransfer);
        before.Should().NotContain(clientOther);
        before.Should().NotContain(clientQueue);

        using var admin = _factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization = Bearer(Guid.NewGuid(), AppRoles.Admin);
        var moved = await admin.PutAsJsonAsync(
            $"/bookings/{moving}/assigned-manager",
            new AssignManagerRequest(manager2, manager1, null));
        var movedBody = await moved.Content.ReadAsStringAsync();
        moved.StatusCode.Should().Be(HttpStatusCode.OK, movedBody);

        (await ClientIds(grpc, context, manager1)).Should().NotContain(clientTransfer);
        (await ClientIds(grpc, context, manager2)).Should().Contain(clientTransfer);

        await AssertInvalidManager(grpc, context, "");
        await AssertInvalidManager(grpc, context, "not-a-guid");
        await AssertInvalidManager(grpc, context, Guid.Empty.ToString());
    }

    [Fact]
    public async Task Tk38_GetClientBookings_ReturnsEachClientsRows_InvalidIdIsRejected()
    {
        var client1 = Guid.NewGuid();
        var client2 = Guid.NewGuid();
        var client3 = Guid.NewGuid();
        var unknown = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var first = await TakenBooking(client1, managerId);
        var second = await TakenBooking(client1, managerId);
        var third = await TakenBooking(client2, managerId);

        await using var scope = _factory.Services.CreateAsyncScope();
        var grpc = CreateGrpc(scope.ServiceProvider);
        var response = await grpc.GetClientBookings(
            new GetClientBookingsRequest
            {
                ClientIds = { client1.ToString(), client2.ToString(), client3.ToString(), unknown.ToString() }
            },
            new TestServerCallContext());

        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        await AssertBooking(db, response, first, client1, managerId, BookingStatus.New);
        await AssertBooking(db, response, second, client1, managerId, BookingStatus.New);
        await AssertBooking(db, response, third, client2, managerId, BookingStatus.New);
        response.Bookings.Should().HaveCount(3);
        response.Bookings.Should().NotContain(item => item.ClientId == client3.ToString() || item.ClientId == unknown.ToString());

        var invalid = grpc.GetClientBookings(
            new GetClientBookingsRequest { ClientIds = { client1.ToString(), "not-a-guid" } },
            new TestServerCallContext());
        var error = await Assert.ThrowsAsync<RpcException>(async () => await invalid);
        error.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task Tk4_GetClientBookings_Accepts100AndRejects101BeforeDatabase()
    {
        var client1 = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var bookingId = await TakenBooking(client1, managerId);
        var hundred = Enumerable.Range(0, 99).Select(_ => Guid.NewGuid()).Append(client1).ToArray();

        await using var scope = _factory.Services.CreateAsyncScope();
        var grpc = CreateGrpc(scope.ServiceProvider);
        var acceptedRequest = new GetClientBookingsRequest();
        acceptedRequest.ClientIds.AddRange(hundred.Select(id => id.ToString()));
        var accepted = await grpc.GetClientBookings(acceptedRequest, new TestServerCallContext());
        accepted.Bookings.Should().Contain(item => item.BookingId == bookingId.ToString());

        var guard = new GuardBookingRepository();
        var limited = new BookingGrpcService(
            guard,
            scope.ServiceProvider.GetRequiredService<IIdentityGrpcClient>(),
            scope.ServiceProvider.GetRequiredService<TravelAgency.Booking.Application.Features.Bookings.IManagerBookingQueue>(),
            scope.ServiceProvider.GetRequiredService<TravelAgency.Booking.Application.Cleanup.ITourCatalogCleanupStore>());
        var rejected = new GetClientBookingsRequest();
        rejected.ClientIds.AddRange(Enumerable.Range(0, 101).Select(_ => Guid.NewGuid().ToString()));
        var act = async () => await limited.GetClientBookings(rejected, new TestServerCallContext());

        var rejectedError = await act.Should().ThrowAsync<RpcException>();
        rejectedError.Which.StatusCode.Should().Be(StatusCode.InvalidArgument);
        guard.ListClientBookingsCalls.Should().Be(0);
    }

    private async Task AssertBooking(
        BookingDbContext db,
        GetClientBookingsResponse response,
        Guid bookingId,
        Guid clientId,
        Guid managerId,
        BookingStatus status)
    {
        var item = response.Bookings.Should().ContainSingle(row => row.BookingId == bookingId.ToString()).Which;
        item.ClientId.Should().Be(clientId.ToString());
        item.Status.Should().Be(status.ToString());
        item.AssignedManagerId.Should().Be(managerId.ToString());

        var stored = await db.Bookings.AsNoTracking().SingleAsync(booking => booking.Id == bookingId);
        var parsed = DateTime.Parse(item.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        var storedUtc = stored.CreatedAt.Kind == DateTimeKind.Utc
            ? stored.CreatedAt
            : DateTime.SpecifyKind(stored.CreatedAt, DateTimeKind.Utc);
        parsed.ToUniversalTime().Should().Be(storedUtc);
    }

    private async Task<Guid> TakenBooking(Guid clientId, Guid managerId)
    {
        var bookingId = await CreateOnly(clientId);
        using var manager = _factory.CreateClient();
        manager.DefaultRequestHeaders.Authorization = Bearer(managerId, AppRoles.Manager);
        var taken = await manager.PostAsJsonAsync($"/bookings/{bookingId}/take", new TakeBookingRequest(null));
        var body = await taken.Content.ReadAsStringAsync();
        taken.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return bookingId;
    }

    private async Task<Guid> CreateOnly(Guid clientId)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = Bearer(clientId, AppRoles.Client);
        var created = await client.PostAsJsonAsync("/bookings", new CreateBookingRequest(Guid.NewGuid(), null));
        var body = await created.Content.ReadAsStringAsync();
        created.StatusCode.Should().Be(HttpStatusCode.Created, body);
        var booking = JsonSerializer.Deserialize<BookingDto>(body, JsonOptions);
        booking.Should().NotBeNull();
        return booking!.Id;
    }

    private async Task Cancel(Guid bookingId, Guid managerId)
    {
        using var manager = _factory.CreateClient();
        manager.DefaultRequestHeaders.Authorization = Bearer(managerId, AppRoles.Manager);
        var response = await manager.PatchAsJsonAsync(
            $"/bookings/{bookingId}/status",
            new ChangeBookingStatusRequest(BookingStatus.Cancelled));
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
    }

    private void StubManager(Guid managerId)
    {
        _factory.IdentityGrpcClientMock
            .Setup(client => client.GetUserRoleAsync(managerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserRoleLookup(true, AppRoles.Manager));
        _factory.IdentityGrpcClientMock
            .Setup(client => client.GetUserSummaryAsync(managerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserSummary(managerId.ToString(), "manager@example.com", "Тест", "Менеджер", AppRoles.Manager));
    }

    private static BookingGrpcService CreateGrpc(IServiceProvider services) =>
        new(services.GetRequiredService<TravelAgency.Booking.Domain.Interfaces.IBookingRepository>(),
            services.GetRequiredService<IIdentityGrpcClient>(),
            services.GetRequiredService<TravelAgency.Booking.Application.Features.Bookings.IManagerBookingQueue>(),
            services.GetRequiredService<TravelAgency.Booking.Application.Cleanup.ITourCatalogCleanupStore>());

    private static async Task<IReadOnlyList<Guid>> ClientIds(
        BookingGrpcService grpc,
        ServerCallContext context,
        Guid managerId)
    {
        var response = await grpc.ListManagerClientIds(
            new ListManagerClientIdsRequest { ManagerId = managerId.ToString() },
            context);
        return response.ClientIds.Select(Guid.Parse).ToList();
    }

    private static async Task AssertInvalidManager(BookingGrpcService grpc, ServerCallContext context, string managerId)
    {
        var call = grpc.ListManagerClientIds(new ListManagerClientIdsRequest { ManagerId = managerId }, context);
        var error = await Assert.ThrowsAsync<RpcException>(async () => await call);
        error.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    private static AuthenticationHeaderValue Bearer(Guid userId, string role) =>
        new("Bearer", JwtTokenHelper.GenerateToken(userId, role));

    private sealed class TestServerCallContext : ServerCallContext
    {
        protected override string MethodCore => "test";
        protected override string HostCore => "localhost";
        protected override string PeerCore => "peer";
        protected override DateTime DeadlineCore => new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        protected override Metadata RequestHeadersCore { get; } = [];
        protected override CancellationToken CancellationTokenCore => CancellationToken.None;
        protected override Metadata ResponseTrailersCore { get; } = [];
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore => new("peer", []);

        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) =>
            throw new NotSupportedException();

        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }

    private sealed class GuardBookingRepository : TravelAgency.Booking.Domain.Interfaces.IBookingRepository
    {
        public int ListClientBookingsCalls { get; private set; }

        public Task<IReadOnlyList<BookingClientView>> ListClientBookingsAsync(
            IReadOnlyCollection<Guid> clientIds,
            CancellationToken ct = default)
        {
            ListClientBookingsCalls++;
            return Task.FromException<IReadOnlyList<BookingClientView>>(new InvalidOperationException("К базе обращаться нельзя."));
        }

        public Task<TravelAgency.Booking.Domain.Entities.Booking?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
            Task.FromException<TravelAgency.Booking.Domain.Entities.Booking?>(new InvalidOperationException());

        public Task<IReadOnlyList<TravelAgency.Booking.Domain.Entities.Booking>> GetByClientIdAsync(Guid clientId, CancellationToken ct = default) =>
            Task.FromException<IReadOnlyList<TravelAgency.Booking.Domain.Entities.Booking>>(new InvalidOperationException());

        public Task<IReadOnlyList<TravelAgency.Booking.Domain.Entities.Booking>> GetAllForManagersAsync(CancellationToken ct = default) =>
            Task.FromException<IReadOnlyList<TravelAgency.Booking.Domain.Entities.Booking>>(new InvalidOperationException());

        public Task<IReadOnlyList<Guid>> ListClientIdsByManagerAsync(Guid managerId, CancellationToken ct = default) =>
            Task.FromException<IReadOnlyList<Guid>>(new InvalidOperationException());

        public Task<Guid?> GetPreferredManagerIdAsync(Guid clientId, CancellationToken ct = default) =>
            Task.FromException<Guid?>(new InvalidOperationException());

        public Task<IReadOnlyList<TravelAgency.Booking.Domain.Entities.Booking>> ListUnfinishedByManagerAsync(
            Guid managerId,
            CancellationToken ct = default) =>
            Task.FromException<IReadOnlyList<TravelAgency.Booking.Domain.Entities.Booking>>(new InvalidOperationException());

        public Task<int> CountUnfinishedByManagerAsync(Guid managerId, CancellationToken ct = default) =>
            Task.FromException<int>(new InvalidOperationException());

        public Task<int> CountUnfinishedQueueAsync(CancellationToken ct = default) =>
            Task.FromException<int>(new InvalidOperationException());

        public void Stage(TravelAgency.Booking.Domain.Entities.Booking booking) =>
            throw new InvalidOperationException();
    }
}
