using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.DTOs.Requests;
using TravelAgency.Booking.Infrastructure.Persistence;
using TravelAgency.Booking.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Booking.IntegrationTests.Bookings;

public sealed class OfferBookingScenarioTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly CustomWebApplicationFactory _factory;
    private readonly Guid _clientId = Guid.NewGuid();
    private readonly Guid _otherClientId = Guid.NewGuid();
    private readonly Guid _managerId = Guid.NewGuid();
    private readonly Guid _adminId = Guid.NewGuid();
    private readonly Guid _offerId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    public OfferBookingScenarioTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _factory.EnsureDbCreated();
        SetupConfirmedSnapshot();
    }

    [Fact]
    public async Task Tk2_CreateOfferBooking_StoresSnapshotAndSubject()
    {
        using var client = Client(_clientId, AppRoles.Client);
        var created = await client.PostAsJsonAsync("/bookings", OfferRequest());
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>(Json);

        body.GetProperty("tourId").ValueKind.Should().Be(JsonValueKind.Null);
        body.GetProperty("subject").GetProperty("kind").GetString().Should().Be("offer");
        body.GetProperty("subject").GetProperty("title").GetString().Should().Be("Отель TR 1");
        body.GetProperty("subject").GetProperty("nights").GetInt32().Should().Be(7);
        body.GetProperty("offer").GetProperty("priceRub").GetString().Should().Be("91000");
        body.GetProperty("offer").GetProperty("priceConfirmed").GetBoolean().Should().BeTrue();
        body.GetProperty("offer").GetProperty("schemaVersion").GetInt32().Should().Be(1);
        AssertNoStaff(body);

        _factory.SupplierGrpcClientMock.Verify(
            s => s.GetOfferSnapshotAsync(_offerId, true, 2, It.Is<IReadOnlyList<int>>(a => a.Count == 0), It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
        _factory.CatalogGrpcClientMock.Verify(
            c => c.GetTourSnapshotAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);

        var bookingId = body.GetProperty("id").GetGuid();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var row = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == bookingId);
        row.SubjectKind.Should().Be("offer");
        row.TourId.Should().BeNull();
        var snapshot = await db.BookingOfferSnapshots.AsNoTracking().SingleAsync(s => s.BookingId == bookingId);
        snapshot.PriceConfirmed.Should().BeTrue();
        snapshot.PublicJson.Should().Contain("91000");
        snapshot.StaffJson.Should().Contain("Оператор Альфа");
        snapshot.PublicJson.Should().NotContain("Оператор Альфа");
        snapshot.PublicJson.Should().NotContain("staff");
        ReadPrice(snapshot.PublicJson).Should().Be(ReadPrice(snapshot.StaffJson) ?? "91000");
        snapshot.PublicJson.Should().Contain("\"priceRub\":\"91000\"");
    }

    [Fact]
    public async Task Tk4_FailedActualize_CreatesBookingWithUnconfirmedPrice()
    {
        _factory.SupplierGrpcClientMock
            .Setup(s => s.GetOfferSnapshotAsync(_offerId, true, It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Snapshot(price: "70000", confirmed: false, actualizedAt: null));

        using var client = Client(_clientId, AppRoles.Client);
        var created = await client.PostAsJsonAsync("/bookings", OfferRequest());
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>(Json);
        body.GetProperty("offer").GetProperty("priceRub").GetString().Should().Be("70000");
        body.GetProperty("offer").GetProperty("priceConfirmed").GetBoolean().Should().BeFalse();

        var bookingId = body.GetProperty("id").GetGuid();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var snapshot = await db.BookingOfferSnapshots.AsNoTracking().SingleAsync(s => s.BookingId == bookingId);
        snapshot.PriceConfirmed.Should().BeFalse();
        snapshot.PublicJson.Should().Contain("\"priceRub\":\"70000\"");
        snapshot.StaffJson.Should().Contain("70000");
    }

    [Fact]
    public async Task Tk5_ExpiredOrMissingOffer_Returns409AndCreatesNothing()
    {
        _factory.SupplierGrpcClientMock
            .Setup(s => s.GetOfferSnapshotAsync(_offerId, true, It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OfferSnapshotResult.Expired());
        _factory.SupplierGrpcClientMock
            .Setup(s => s.GetOfferSnapshotAsync(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"), true, It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OfferSnapshotResult.NotFound());

        using var client = Client(_clientId, AppRoles.Client);
        var expired = await client.PostAsJsonAsync("/bookings", OfferRequest());
        expired.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var expiredJson = await expired.Content.ReadFromJsonAsync<JsonElement>(Json);
        expiredJson.GetProperty("detail").GetString().Should().Be("предложение устарело, повторите поиск");

        var missing = await client.PostAsJsonAsync("/bookings", new
        {
            offerId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
            party = new { adults = 2, childAges = Array.Empty<int>() }
        });
        missing.StatusCode.Should().Be(HttpStatusCode.Conflict);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var offerBookings = await db.Bookings.CountAsync(b => b.ClientId == _clientId && b.SubjectKind == "offer");
        offerBookings.Should().Be(0);
        var snapshotCount = await db.BookingOfferSnapshots.CountAsync(s =>
            db.Bookings.Any(b => b.Id == s.BookingId && b.ClientId == _clientId));
        snapshotCount.Should().Be(0);
    }

    [Fact]
    public async Task Tk6_InvalidSubjectAndAnonymous_AreRejected()
    {
        using var client = Client(_clientId, AppRoles.Client);
        var both = await client.PostAsJsonAsync("/bookings", new { tourId = Guid.NewGuid(), offerId = _offerId });
        both.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var neither = await client.PostAsJsonAsync("/bookings", new { comment = "без предмета" });
        neither.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var anonymous = _factory.CreateClient();
        var unauth = await anonymous.PostAsJsonAsync("/bookings", OfferRequest());
        unauth.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Tk7_OfferBooking_RemainsReadableAfterSearchDataDisappears()
    {
        using var client = Client(_clientId, AppRoles.Client);
        var created = await client.PostAsJsonAsync("/bookings", OfferRequest());
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetGuid();

        _factory.SupplierGrpcClientMock
            .Setup(s => s.GetOfferSnapshotAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OfferSnapshotResult.Expired());

        var read = await client.GetAsync($"/bookings/{id}");
        read.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await read.Content.ReadFromJsonAsync<JsonElement>(Json);
        body.GetProperty("offer").GetProperty("priceRub").GetString().Should().Be("91000");
        body.GetProperty("offer").GetProperty("hotel").GetProperty("name").GetString().Should().Be("Отель TR 1");
        AssertNoStaff(body);
    }

    [Fact]
    public async Task Tk8_ClientDoesNotSeeStaff_ManagerAndAdminDo()
    {
        using var owner = Client(_clientId, AppRoles.Client);
        var created = await owner.PostAsJsonAsync("/bookings", OfferRequest());
        var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>(Json);
        AssertNoStaff(createdBody);
        createdBody.GetProperty("subject").GetProperty("kind").GetString().Should().Be("offer");

        var tour = await owner.PostAsJsonAsync("/bookings", new CreateBookingRequest(Guid.NewGuid(), null));
        var tourBody = await tour.Content.ReadFromJsonAsync<JsonElement>(Json);
        tourBody.GetProperty("subject").GetProperty("kind").GetString().Should().Be("tour");
        tourBody.GetProperty("subject").GetProperty("title").GetString().Should().Be("Test Tour");

        var mine = await owner.GetFromJsonAsync<JsonElement>("/bookings/my", Json);
        foreach (var item in mine.EnumerateArray())
        {
            item.GetProperty("subject").ValueKind.Should().Be(JsonValueKind.Object);
            AssertNoStaff(item);
        }

        var offerId = createdBody.GetProperty("id").GetGuid();
        var one = await owner.GetFromJsonAsync<JsonElement>($"/bookings/{offerId}", Json);
        AssertNoStaff(one);

        using var manager = Client(_managerId, AppRoles.Manager);
        var managerView = await manager.GetFromJsonAsync<JsonElement>($"/bookings/{offerId}", Json);
        managerView.GetProperty("staff").GetProperty("operatorName").GetString().Should().Be("Оператор Альфа");
        managerView.GetProperty("staff").GetProperty("sourceCode").GetString().Should().NotBeNullOrWhiteSpace();

        using var admin = Client(_adminId, AppRoles.Admin);
        var adminView = await admin.GetFromJsonAsync<JsonElement>($"/bookings/{offerId}", Json);
        adminView.GetProperty("staff").GetProperty("sourceOfferRef").GetString().Should().Be("ref-op1-a");
    }

    [Fact]
    public async Task Tk9_OtherClientDenied_OfferBookingOperationsDoNotCallCatalog()
    {
        using var owner = Client(_clientId, AppRoles.Client);
        var created = await owner.PostAsJsonAsync("/bookings", OfferRequest());
        var bookingId = (await created.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetGuid();

        using var other = Client(_otherClientId, AppRoles.Client);
        (await other.GetAsync($"/bookings/{bookingId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await other.PatchAsJsonAsync($"/bookings/{bookingId}/status", new ChangeBookingStatusRequest(Domain.Enums.BookingStatus.Cancelled)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var manager = Client(_managerId, AppRoles.Manager);
        (await manager.PostAsJsonAsync($"/bookings/{bookingId}/take", new TakeBookingRequest(null)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await manager.PatchAsJsonAsync(
            $"/bookings/{bookingId}/status",
            new ChangeBookingStatusRequest(Domain.Enums.BookingStatus.InProgress)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        _factory.CatalogGrpcClientMock.Invocations.Clear();
        var proposal = await manager.PostAsJsonAsync($"/bookings/{bookingId}/proposal", new CreateProposalRequest("ок"));
        proposal.StatusCode.Should().Be(HttpStatusCode.Created);
        var proposalJson = await proposal.Content.ReadAsStringAsync();
        proposalJson.Should().NotContain("Оператор Альфа");
        proposalJson.Should().NotContain("ref-op1-a");
        _factory.CatalogGrpcClientMock.Verify(
            c => c.GetTourSnapshotForExistingBookingAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);

        var status = await manager.PatchAsJsonAsync(
            $"/bookings/{bookingId}/status",
            new ChangeBookingStatusRequest(Domain.Enums.BookingStatus.ProposalSent));
        status.StatusCode.Should().Be(HttpStatusCode.OK);
        AssertNoStaff(await status.Content.ReadFromJsonAsync<JsonElement>(Json));

        var cancelled = await owner.PatchAsJsonAsync(
            $"/bookings/{bookingId}/status",
            new ChangeBookingStatusRequest(Domain.Enums.BookingStatus.Cancelled));
        cancelled.StatusCode.Should().Be(HttpStatusCode.OK);
        AssertNoStaff(await cancelled.Content.ReadFromJsonAsync<JsonElement>(Json));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var outbox = await db.OutboxMessages.AsNoTracking()
            .Where(m => m.Payload.Contains(bookingId.ToString()))
            .ToListAsync();
        outbox.Should().NotBeEmpty();
        foreach (var message in outbox)
        {
            message.Payload.Should().NotContain("Оператор Альфа");
            message.Payload.Should().NotContain("ref-op1-a");
            message.Payload.Should().NotContain("staff");
        }
    }

    [Fact]
    public async Task Tk10_TourBooking_StillWorksWithoutSupplier()
    {
        _factory.SupplierGrpcClientMock.Invocations.Clear();
        using var client = Client(_clientId, AppRoles.Client);
        var created = await client.PostAsJsonAsync("/bookings", new CreateBookingRequest(Guid.NewGuid(), "тур"));
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<BookingDto>(Json);
        body.Should().NotBeNull();
        body!.TourId.Should().NotBeNull();
        body.Subject.Should().NotBeNull();
        body.Subject!.Kind.Should().Be("tour");
        _factory.SupplierGrpcClientMock.Verify(
            s => s.GetOfferSnapshotAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _factory.CatalogGrpcClientMock.Verify(
            c => c.GetTourSnapshotAsync(body.TourId!.Value, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    private void SetupConfirmedSnapshot()
    {
        _factory.SupplierGrpcClientMock
            .Setup(s => s.GetOfferSnapshotAsync(_offerId, true, It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Snapshot("91000", true, "2026-03-10T10:00:00.0000000Z"));
    }

    private OfferSnapshotResult Snapshot(string price, bool confirmed, string? actualizedAt) =>
        OfferSnapshotResult.Ok(new OfferSnapshotData(
            1,
            _offerId,
            new OfferHotelData(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Отель TR 1", "Турция", "Анталья", 5),
            "Москва",
            new DateOnly(2026, 3, 24),
            new DateOnly(2026, 3, 31),
            7,
            2,
            [],
            "Стандарт",
            "AI",
            "Всё включено",
            true,
            [new OfferFlightData("there", "SU", "SU123", "SVO", "AYT", "2026-03-24T08:00:00", "2026-03-24T12:00:00")],
            price,
            price,
            "RUB",
            [new OfferSurchargeData("Топливный сбор", "1500")],
            "available",
            "available",
            true,
            confirmed,
            "2026-03-10T10:00:00.0000000Z",
            actualizedAt,
            new OfferStaffData("scenario", "Сценарий поиска", "OP1", "Оператор Альфа", "ref-op1-a", "https://operator.example/tour/ref-op1-a")));

    private object OfferRequest() => new
    {
        offerId = _offerId,
        party = new { adults = 2, childAges = Array.Empty<int>() },
        comment = "предложение"
    };

    private HttpClient Client(Guid userId, string role)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(userId, role));
        return client;
    }

    private static void AssertNoStaff(JsonElement body)
    {
        var json = body.GetRawText();
        json.Should().NotContain("Оператор Альфа");
        json.Should().NotContain("operator.example");
        json.Should().NotContain("ref-op1-a");
        json.Should().NotContain("sourceOfferRef");
        json.Should().NotContain("sourceTourUrl");
        if (body.TryGetProperty("staff", out var staff))
            staff.ValueKind.Should().Be(JsonValueKind.Null);
    }

    private static string? ReadPrice(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.TryGetProperty("priceRub", out var price))
            return price.GetString();
        return null;
    }
}
