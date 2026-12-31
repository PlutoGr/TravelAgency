using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.DTOs.Requests;
using TravelAgency.Booking.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Booking.IntegrationTests.Bookings;

[Collection(BookingPostgresCollection.Name)]
public class CreateProposalSnapshotUtcTests
{
    private readonly ProposalUtcWebApplicationFactory _factory;
    private readonly HttpClient _client;
    private readonly Guid _clientId = Guid.NewGuid();
    private readonly Guid _managerId = Guid.NewGuid();

    public CreateProposalSnapshotUtcTests(ProposalUtcWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task CreateProposal_WhenSavedSnapshotIsUtc_PersistsTheSameUtcInstant()
    {
        var bookingId = _factory.SeedTourBooking(_clientId);

        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(_managerId, AppRoles.Manager));
        var taken = await _client.PostAsJsonAsync($"/bookings/{bookingId}/take", new TakeBookingRequest(null));
        taken.StatusCode.Should().Be(HttpStatusCode.OK, await taken.Content.ReadAsStringAsync());
        await _client.PatchAsJsonAsync(
            $"/bookings/{bookingId}/status",
            new ChangeBookingStatusRequest(Domain.Enums.BookingStatus.InProgress));
        var proposalResponse = await _client.PostAsJsonAsync(
            $"/bookings/{bookingId}/proposal",
            new CreateProposalRequest("Снимок в UTC"));
        var proposalBody = await proposalResponse.Content.ReadAsStringAsync();
        proposalResponse.StatusCode.Should().Be(HttpStatusCode.Created, proposalBody);

        var stored = await _factory.ReadSnapshotTakenAtAsync(bookingId);
        stored.Kind.Should().Be(DateTimeKind.Utc);
        stored.Should().Be(ProposalUtcWebApplicationFactory.CatalogSnapshotTakenAtUtc);
    }
}
