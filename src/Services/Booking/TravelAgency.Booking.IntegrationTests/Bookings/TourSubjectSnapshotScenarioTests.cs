using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.Cleanup;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.DTOs.Requests;
using TravelAgency.Booking.Application.Snapshots;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Infrastructure.Persistence;
using TravelAgency.Booking.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.IntegrationTests.Bookings;

public sealed class TourSubjectSnapshotScenarioTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private static readonly DateTime FixedAt = new(2026, 3, 10, 10, 0, 0, DateTimeKind.Utc);

    private readonly CustomWebApplicationFactory _factory;
    private readonly Guid _clientId = Guid.NewGuid();
    private readonly Guid _managerId = Guid.NewGuid();
    private readonly Guid _otherManagerId = Guid.NewGuid();

    public TourSubjectSnapshotScenarioTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _factory.EnsureDbCreated();
    }

    [Fact]
    public async Task Tk1_Fill_WritesSubjectSnapshotForTourBookings_AndLeavesOfferSnapshot()
    {
        var publishedTour = Guid.NewGuid();
        var unpublishedTour = Guid.NewGuid();
        var publishedBooking = SeedTourBooking(publishedTour, "Опубликованный тур");
        var unpublishedBooking = SeedTourBooking(unpublishedTour, "Снятый тур");
        var offerBooking = await CreateOfferBookingAsync();

        _factory.CatalogGrpcClientMock
            .Setup(c => c.GetTourSnapshotsForExistingBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                ids.Select(id => Snapshot(id, id == unpublishedTour ? "Снятый тур" : "Опубликованный тур")).ToList());

        await FillAsync();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var published = await db.BookingSubjectSnapshots.SingleAsync(s => s.BookingId == publishedBooking);
        published.Title.Should().Be("Опубликованный тур");
        published.Country.Should().Be("Турция");
        published.Nights.Should().Be(7);
        published.StartDate.Should().Be(new DateOnly(2026, 4, 10));
        published.Description.Should().NotBeNullOrWhiteSpace();
        published.Price.Should().Be(120000);
        published.Currency.Should().Be("RUB");
        published.DurationDays.Should().Be(7);

        var unpublished = await db.BookingSubjectSnapshots.SingleAsync(s => s.BookingId == unpublishedBooking);
        unpublished.Title.Should().Be("Снятый тур");

        (await db.BookingSubjectSnapshots.AnyAsync(s => s.BookingId == offerBooking)).Should().BeFalse();
        var offer = await db.BookingOfferSnapshots.SingleAsync(s => s.BookingId == offerBooking);
        offer.PublicJson.Should().Contain("Отель TR 1");
    }

    [Fact]
    public async Task Tk2_Fill_IsIdempotent_AndDoesNotOverwrite()
    {
        var tourId = Guid.NewGuid();
        var bookingId = SeedTourBooking(tourId, "Первое название");
        _factory.CatalogGrpcClientMock
            .Setup(c => c.GetTourSnapshotsForExistingBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([Snapshot(tourId, "Первое название")]);

        await Task.WhenAll(FillAsync(), FillAsync());
        await FillAsync();

        _factory.CatalogGrpcClientMock
            .Setup(c => c.GetTourSnapshotsForExistingBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([Snapshot(tourId, "Новое название")]);
        await FillAsync();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var rows = await db.BookingSubjectSnapshots.Where(s => s.BookingId == bookingId).ToListAsync();
        rows.Should().ContainSingle();
        rows[0].Title.Should().Be("Первое название");
    }

    [Fact]
    public async Task Fill_SkipsUnreadableOldestBatch_AndWritesNewerBooking()
    {
        var missingTour = Guid.NewGuid();
        for (var i = 0; i < TourSubjectSnapshotFill.BatchSize; i++)
            SeedTourBooking(missingTour, "Старый тур");

        var liveTour = Guid.NewGuid();
        var liveBooking = SeedTourBooking(liveTour, "Новый тур");

        _factory.CatalogGrpcClientMock
            .Setup(c => c.GetTourSnapshotsForExistingBookingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                ids.Where(id => id == liveTour).Select(id => Snapshot(id, "Новый тур")).ToList());

        await FillAsync();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        (await db.BookingSubjectSnapshots.AnyAsync(s => s.BookingId == liveBooking)).Should().BeTrue();
        (await db.Bookings.CountAsync(b => b.TourId == missingTour && b.SubjectSnapshot == null)).Should().Be(TourSubjectSnapshotFill.BatchSize);
    }

    [Fact]
    public async Task Tk10_RemovedTourBooking_ReadsSavedTitleWithoutServerError()
    {
        var tourId = Guid.NewGuid();
        using var client = Client(_clientId, AppRoles.Client);
        var created = await client.PostAsJsonAsync("/bookings", new CreateBookingRequest(tourId, "тур"));
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var bookingId = (await created.Content.ReadFromJsonAsync<BookingDto>(Json))!.Id;

        using var offerClient = Client(_clientId, AppRoles.Client);
        SetupOffer();
        var offerCreated = await offerClient.PostAsJsonAsync("/bookings", OfferBody());
        offerCreated.EnsureSuccessStatusCode();
        var offerId = (await offerCreated.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetGuid();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<ITourCatalogCleanupStore>();
            await store.CompleteAsync([tourId], CancellationToken.None);
        }

        var page = await client.GetAsync($"/bookings/{bookingId}");
        page.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await page.Content.ReadFromJsonAsync<JsonElement>(Json);
        body.GetProperty("subject").GetProperty("title").GetString().Should().Be("Test Tour");
        body.GetProperty("subject").GetProperty("removed").GetBoolean().Should().BeTrue();
        body.GetProperty("subject").GetProperty("removedText").GetString().Should().Be("тур снят с продажи");
        AssertNoStaff(body);

        var mine = await client.GetFromJsonAsync<List<BookingDto>>("/bookings/my", Json);
        mine.Should().Contain(item => item.Id == bookingId && item.Subject!.Title == "Test Tour" && item.Subject.Removed);

        using var manager = Client(_managerId, AppRoles.Manager);
        await manager.PostAsJsonAsync($"/bookings/{bookingId}/take", new TakeBookingRequest(null));
        var managerList = await manager.GetFromJsonAsync<List<BookingDto>>("/bookings?assigned=me", Json);
        managerList.Should().Contain(item => item.Id == bookingId && item.Subject!.RemovedText == "тур снят с продажи");

        _factory.IdentityGrpcClientMock
            .Setup(c => c.ReadCardProfileAsync(_clientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdentityCardProfileRead(
                IdentityReadKind.Found,
                new IdentityCardProfile("client@example.com", "Клиент Тест", AppRoles.Client, null)));
        _factory.IdentityGrpcClientMock
            .Setup(c => c.ReadUserPhoneAsync(_clientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserPhoneRead(IdentityReadKind.Found, string.Empty));
        var cardResponse = await manager.GetAsync($"/bookings/clients/{_clientId}");
        cardResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var card = await cardResponse.Content.ReadFromJsonAsync<JsonElement>(Json);
        card.GetProperty("bookings").EnumerateArray()
            .Should().Contain(item => item.GetProperty("id").GetGuid() == bookingId
                && item.GetProperty("subject").GetProperty("title").GetString() == "Test Tour");

        var offerPage = await client.GetFromJsonAsync<JsonElement>($"/bookings/{offerId}", Json);
        offerPage.GetProperty("subject").GetProperty("kind").GetString().Should().Be("offer");
        offerPage.GetProperty("subject").GetProperty("title").GetString().Should().Be("Отель TR 1");
        AssertNoStaff(offerPage);
    }

    [Fact]
    public async Task Tk11_ProposalOnRemovedTour_UsesSavedSnapshotWithoutCatalog()
    {
        var tourId = Guid.NewGuid();
        using var client = Client(_clientId, AppRoles.Client);
        var created = await client.PostAsJsonAsync("/bookings", new CreateBookingRequest(tourId, "тур"));
        var bookingId = (await created.Content.ReadFromJsonAsync<BookingDto>(Json))!.Id;

        using var manager = Client(_managerId, AppRoles.Manager);
        await manager.PostAsJsonAsync($"/bookings/{bookingId}/take", new TakeBookingRequest(null));
        await manager.PatchAsJsonAsync($"/bookings/{bookingId}/status", new ChangeBookingStatusRequest(BookingStatus.InProgress));
        var first = await manager.PostAsJsonAsync($"/bookings/{bookingId}/proposal", new CreateProposalRequest("первое"));
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstId = (await first.Content.ReadFromJsonAsync<ProposalDto>(Json))!.Id;

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<ITourCatalogCleanupStore>();
            await store.CompleteAsync([tourId], CancellationToken.None);
        }

        _factory.CatalogGrpcClientMock.Invocations.Clear();
        var second = await manager.PostAsJsonAsync($"/bookings/{bookingId}/proposal", new CreateProposalRequest("из снимка"));
        second.StatusCode.Should().Be(HttpStatusCode.Created);
        _factory.CatalogGrpcClientMock.Verify(
            c => c.GetTourSnapshotForExistingBookingAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);

        using var other = _factory.CreateClient();
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            JwtTokenHelper.GenerateToken(_otherManagerId, AppRoles.Manager, []));
        var deniedManager = await other.PostAsJsonAsync($"/bookings/{bookingId}/proposal", new CreateProposalRequest("чужой"));
        deniedManager.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var deniedClient = await client.PostAsJsonAsync($"/bookings/{bookingId}/proposal", new CreateProposalRequest("клиент"));
        deniedClient.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var page = await manager.GetFromJsonAsync<BookingDto>($"/bookings/{bookingId}", Json);
        page!.Proposals.Should().Contain(p => p.Id == firstId);
        page.Proposals.Should().HaveCount(2);
    }

    [Fact]
    public async Task Tk12_HotelFavorites_AreOwnedAndRejectDuplicates()
    {
        var hotelId = Guid.NewGuid();
        using var client = Client(_clientId, AppRoles.Client);
        var added = await client.PostAsync($"/favorites/{hotelId}", null);
        added.StatusCode.Should().Be(HttpStatusCode.Created);
        (await added.Content.ReadFromJsonAsync<FavoriteDto>(Json))!.HotelId.Should().Be(hotelId);

        var duplicate = await client.PostAsync($"/favorites/{hotelId}", null);
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var raceHotel = Guid.NewGuid();
        using var clientA = Client(_clientId, AppRoles.Client);
        using var clientB = Client(_clientId, AppRoles.Client);
        var concurrent = await Task.WhenAll(
            clientA.PostAsync($"/favorites/{raceHotel}", null),
            clientB.PostAsync($"/favorites/{raceHotel}", null));
        concurrent.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        concurrent.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);

        var list = await client.GetFromJsonAsync<List<FavoriteDto>>("/favorites", Json);
        list.Should().Contain(f => f.HotelId == hotelId);

        using var other = Client(Guid.NewGuid(), AppRoles.Client);
        var foreign = await other.DeleteAsync($"/favorites/{hotelId}");
        foreign.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var otherList = await other.GetFromJsonAsync<List<FavoriteDto>>("/favorites", Json);
        otherList.Should().NotContain(f => f.HotelId == hotelId);

        using var anonymous = _factory.CreateClient();
        (await anonymous.PostAsync($"/favorites/{hotelId}", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await client.DeleteAsync($"/favorites/{hotelId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Tk14_MigrationKeepsTourFavoritesUntilCleanup()
    {
        var tourId = Guid.NewGuid();
        _factory.UseDbContext(db =>
        {
            db.Favorites.Add(Favorite.Create(_clientId, tourId));
            db.SaveChanges();
        });

        using var client = Client(_clientId, AppRoles.Client);
        var list = await client.GetFromJsonAsync<List<FavoriteDto>>("/favorites", Json);
        list.Should().Contain(f => f.TourId == tourId && f.HotelId == null);

        await using var scope = _factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ITourCatalogCleanupStore>();
        var check = await store.CheckSnapshotsAsync([tourId], CancellationToken.None);
        check.Complete.Should().BeTrue();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        (await db.Favorites.CountAsync(f => f.TourId == tourId)).Should().Be(1);

        await store.CompleteAsync([tourId], CancellationToken.None);
        (await db.Favorites.CountAsync(f => f.TourId == tourId)).Should().Be(0);
    }

    private Guid SeedTourBooking(Guid tourId, string title)
    {
        var booking = BookingEntity.Create(_clientId, tourId, "снимок");
        booking.RememberTourSnapshot(title, 7);
        _factory.UseDbContext(db =>
        {
            db.Bookings.Add(booking);
            db.SaveChanges();
        });
        return booking.Id;
    }

    private async Task FillAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var fill = scope.ServiceProvider.GetRequiredService<TourSubjectSnapshotFill>();
        await fill.FillOnceAsync(CancellationToken.None);
        await fill.FillOnceAsync(CancellationToken.None);
    }

    private async Task<Guid> CreateOfferBookingAsync()
    {
        SetupOffer();
        using var client = Client(_clientId, AppRoles.Client);
        var created = await client.PostAsJsonAsync("/bookings", OfferBody());
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetGuid();
    }

    private void SetupOffer()
    {
        var offerId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        _factory.SupplierGrpcClientMock
            .Setup(s => s.GetOfferSnapshotAsync(offerId, true, It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OfferSnapshotResult.Ok(new OfferSnapshotData(
                1, offerId,
                new OfferHotelData(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Отель TR 1", "Турция", "Анталья", 5),
                "Москва", new DateOnly(2026, 3, 24), new DateOnly(2026, 3, 31), 7, 2, [],
                "Стандарт", "AI", "Всё включено", true, [], "91000", null, null, [],
                "available", "available", true, true, "2026-03-10T10:00:00.0000000Z", "2026-03-10T10:00:00.0000000Z",
                new OfferStaffData("scenario", "Сценарий поиска", "OP1", "Оператор Альфа", "ref-op1-a", null))));
    }

    private static object OfferBody() => new
    {
        offerId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
        party = new { adults = 2, childAges = Array.Empty<int>() },
        comment = "предложение"
    };

    private static BookingTourSnapshotDto Snapshot(Guid tourId, string title) =>
        new(tourId, title, "Описание", 120000m, "RUB", 7, FixedAt, "Турция",
            new DateOnly(2026, 4, 10), new DateOnly(2026, 4, 17), 7);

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
        json.Should().NotContain("sourceCode");
        json.Should().NotContain("operatorName");
        json.Should().NotContain("sourceOfferRef");
    }
}
