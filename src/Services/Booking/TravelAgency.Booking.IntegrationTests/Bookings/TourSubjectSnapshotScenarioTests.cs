using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.DTOs.Requests;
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
    public async Task Tk3_OldTourBooking_ReadsSavedSnapshotWithoutCatalog()
    {
        var bookingId = _factory.SeedTourBooking(_clientId, title: "Опубликованный тур");
        var removedId = _factory.SeedTourBooking(_clientId, title: "Снятый тур", removed: true);
        var offerBooking = await CreateOfferBookingAsync();

        using var client = Client(_clientId, AppRoles.Client);
        var page = await client.GetAsync($"/bookings/{bookingId}");
        page.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await page.Content.ReadFromJsonAsync<JsonElement>(Json);
        body.GetProperty("subject").GetProperty("title").GetString().Should().Be("Опубликованный тур");
        body.GetProperty("subject").GetProperty("nights").GetInt32().Should().Be(7);
        AssertNoStaff(body);

        var removed = await client.GetFromJsonAsync<JsonElement>($"/bookings/{removedId}", Json);
        removed.GetProperty("subject").GetProperty("title").GetString().Should().Be("Снятый тур");
        removed.GetProperty("subject").GetProperty("removed").GetBoolean().Should().BeTrue();
        removed.GetProperty("subject").GetProperty("removedText").GetString().Should().Be("тур снят с продажи");
        AssertNoStaff(removed);

        var mine = await client.GetFromJsonAsync<List<BookingDto>>("/bookings/my", Json);
        mine.Should().Contain(item => item.Id == bookingId && item.Subject!.Title == "Опубликованный тур");
        mine.Should().Contain(item => item.Id == removedId && item.Subject!.RemovedText == "тур снят с продажи");

        using var manager = Client(_managerId, AppRoles.Manager);
        await manager.PostAsJsonAsync($"/bookings/{removedId}/take", new TakeBookingRequest(null));
        var managerList = await manager.GetFromJsonAsync<List<BookingDto>>("/bookings?assigned=me", Json);
        managerList.Should().Contain(item => item.Id == removedId && item.Subject!.RemovedText == "тур снят с продажи");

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
            .Should().Contain(item => item.GetProperty("id").GetGuid() == removedId
                && item.GetProperty("subject").GetProperty("title").GetString() == "Снятый тур");

        var offerPage = await client.GetFromJsonAsync<JsonElement>($"/bookings/{offerBooking}", Json);
        offerPage.GetProperty("subject").GetProperty("kind").GetString().Should().Be("offer");
        offerPage.GetProperty("subject").GetProperty("title").GetString().Should().Be("Отель TR 1");
        AssertNoStaff(offerPage);
    }

    [Fact]
    public async Task Tk3_OldTourBookingWithoutSnapshot_ReadsFallbackWithoutServerError()
    {
        var bookingId = _factory.SeedTourBooking(_clientId, title: "Старое название", withSnapshot: false);
        using var client = Client(_clientId, AppRoles.Client);
        var page = await client.GetAsync($"/bookings/{bookingId}");
        page.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await page.Content.ReadFromJsonAsync<JsonElement>(Json);
        body.GetProperty("subject").GetProperty("title").GetString().Should().Be("Старое название");
        AssertNoStaff(body);
    }

    [Fact]
    public async Task Tk4_ProposalOnSavedTourAndOffer_UsesSavedSnapshots()
    {
        var bookingId = _factory.SeedTourBooking(_clientId, title: "Сохранённый тур");
        var offerId = await CreateOfferBookingAsync();

        using var manager = Client(_managerId, AppRoles.Manager);
        await manager.PostAsJsonAsync($"/bookings/{bookingId}/take", new TakeBookingRequest(null));
        await manager.PatchAsJsonAsync($"/bookings/{bookingId}/status", new ChangeBookingStatusRequest(BookingStatus.InProgress));
        var first = await manager.PostAsJsonAsync($"/bookings/{bookingId}/proposal", new CreateProposalRequest("первое"));
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstProposal = await first.Content.ReadFromJsonAsync<ProposalDto>(Json);
        var firstId = firstProposal!.Id;
        firstProposal.TourSnapshot.Title.Should().Be("Сохранённый тур");

        var second = await manager.PostAsJsonAsync($"/bookings/{bookingId}/proposal", new CreateProposalRequest("из снимка"));
        second.StatusCode.Should().Be(HttpStatusCode.Created);

        using var other = _factory.CreateClient();
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            JwtTokenHelper.GenerateToken(_otherManagerId, AppRoles.Manager, []));
        var deniedManager = await other.PostAsJsonAsync($"/bookings/{bookingId}/proposal", new CreateProposalRequest("чужой"));
        deniedManager.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var client = Client(_clientId, AppRoles.Client);
        var deniedClient = await client.PostAsJsonAsync($"/bookings/{bookingId}/proposal", new CreateProposalRequest("клиент"));
        deniedClient.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var page = await manager.GetFromJsonAsync<BookingDto>($"/bookings/{bookingId}", Json);
        page!.Proposals.Should().Contain(p => p.Id == firstId);
        page.Proposals.Should().HaveCount(2);

        await manager.PostAsJsonAsync($"/bookings/{offerId}/take", new TakeBookingRequest(null));
        await manager.PatchAsJsonAsync($"/bookings/{offerId}/status", new ChangeBookingStatusRequest(BookingStatus.InProgress));
        var offerProposal = await manager.PostAsJsonAsync($"/bookings/{offerId}/proposal", new CreateProposalRequest("предложение"));
        offerProposal.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerDto = await offerProposal.Content.ReadFromJsonAsync<ProposalDto>(Json);
        offerDto!.TourSnapshot.Title.Should().Be("Отель TR 1");
    }

    [Fact]
    public async Task Tk6_HotelFavorites_AreOwnedAndRejectDuplicates()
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
    public async Task Tk2_TourIdBooking_Returns400AndCreatesNothing()
    {
        using var client = Client(_clientId, AppRoles.Client);
        var tourOnly = await client.PostAsJsonAsync("/bookings", new { tourId = Guid.NewGuid(), comment = "тур" });
        tourOnly.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        ((int)tourOnly.StatusCode).Should().BeLessThan(500);

        var neither = await client.PostAsJsonAsync("/bookings", new { comment = "без предмета" });
        neither.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        (await db.Bookings.CountAsync(b => b.ClientId == _clientId)).Should().Be(0);
        (await db.OutboxMessages.CountAsync(m => m.Payload.Contains(_clientId.ToString()))).Should().Be(0);
    }

    private async Task<Guid> CreateOfferBookingAsync()
    {
        using var client = Client(_clientId, AppRoles.Client);
        var created = await client.PostAsJsonAsync("/bookings", new
        {
            offerId = CustomWebApplicationFactory.DefaultOfferId,
            party = new { adults = 2, childAges = Array.Empty<int>() },
            comment = "предложение"
        });
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetGuid();
    }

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
