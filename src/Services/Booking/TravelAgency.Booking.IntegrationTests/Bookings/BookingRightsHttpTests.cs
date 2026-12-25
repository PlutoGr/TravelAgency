using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.DTOs.Requests;
using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.IntegrationTests.Bookings;

public class BookingRightsHttpTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly DateTime Moment = new(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc);

    private readonly CustomWebApplicationFactory _factory;

    public BookingRightsHttpTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _factory.EnsureDbCreated();
        _factory.IdentityGrpcClientMock
            .Setup(client => client.GetUsersSummariesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                IdentityUsersRead.Ok(ids.Select(id => new UserSummary(
                    id.ToString(), "manager@example.com", "Имя", "Фамилия", AppRoles.Manager)).ToList()));
    }

    [Fact]
    public async Task QueueAndForeignBooking_FollowRightsFromTheToken()
    {
        var clientId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var strangerId = Guid.NewGuid();
        var queueId = Seed(clientId, null);
        var foreignId = Seed(Guid.NewGuid(), ownerId);

        using var bare = As(strangerId, AppRoles.Manager, []);
        (await bare.GetAsync("/bookings?assigned=queue")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await bare.PostAsJsonAsync($"/bookings/{queueId}/take", new TakeBookingRequest(null)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await bare.GetAsync($"/bookings/{foreignId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var queue = As(strangerId, AppRoles.Manager, [ManagerRights.TakeQueue]);
        var queued = await queue.GetFromJsonAsync<List<BookingDto>>("/bookings?assigned=queue");
        queued.Should().Contain(item => item.Id == queueId);

        using var viewer = As(strangerId, AppRoles.Manager, [ManagerRights.OthersClients]);
        (await viewer.GetAsync($"/bookings/{foreignId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await viewer.PatchAsJsonAsync(
            $"/bookings/{foreignId}/status",
            new ChangeBookingStatusRequest(BookingStatus.Cancelled)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var manager = As(strangerId, AppRoles.Manager, [ManagerRights.ManageForeignBookings]);
        (await manager.PatchAsJsonAsync(
            $"/bookings/{foreignId}/status",
            new ChangeBookingStatusRequest(BookingStatus.Cancelled)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        using var admin = As(Guid.NewGuid(), AppRoles.Admin, []);
        (await admin.GetAsync("/bookings?assigned=queue")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task BlockedManager_IsNotATransferTarget()
    {
        var ownerId = Guid.NewGuid();
        var blockedId = Guid.NewGuid();
        var bookingId = Seed(Guid.NewGuid(), ownerId);
        _factory.IdentityGrpcClientMock
            .Setup(client => client.GetUserRoleAsync(blockedId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserRoleLookup(true, AppRoles.Manager, true));

        using var owner = As(ownerId, AppRoles.Manager, []);
        var response = await owner.PutAsJsonAsync(
            $"/bookings/{bookingId}/assigned-manager",
            new AssignManagerRequest(blockedId, ownerId, null));
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        json.RootElement.GetProperty("detail").GetString().Should().Contain("заблокирован");
    }

    private HttpClient As(Guid userId, string role, IReadOnlyList<string> rights)
    {
        var http = _factory.CreateClient();
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(userId, role, rights));
        return http;
    }

    private Guid Seed(Guid clientId, Guid? managerId)
    {
        var booking = BookingEntity.Create(clientId, Guid.NewGuid(), null, managerId);
        booking.GetType().GetProperty(nameof(BookingEntity.CreatedAt))!.SetValue(booking, Moment);
        _factory.UseDbContext(db =>
        {
            db.Bookings.Add(booking);
            db.SaveChanges();
        });
        return booking.Id;
    }
}
