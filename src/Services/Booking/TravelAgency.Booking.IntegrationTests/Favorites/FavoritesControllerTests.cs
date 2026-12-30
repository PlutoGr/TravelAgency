using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Booking.IntegrationTests.Favorites;

public class FavoritesControllerTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;
    private readonly Guid _clientId = Guid.NewGuid();

    public FavoritesControllerTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        factory.EnsureDbCreated();
    }

    private void AuthorizeAsClient() =>
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(_clientId, AppRoles.Client));

    private void ClearAuthorization() =>
        _client.DefaultRequestHeaders.Authorization = null;

    [Fact]
    public async Task GetFavorites_AsClient_ShouldReturn200WithList()
    {
        AuthorizeAsClient();

        var response = await _client.GetAsync("/favorites");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<List<FavoriteDto>>();
        result.Should().NotBeNull();
    }

    [Fact]
    public async Task GetFavorites_Unauthenticated_ShouldReturn401()
    {
        ClearAuthorization();

        var response = await _client.GetAsync("/favorites");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AddFavorite_AsClient_ShouldReturn201()
    {
        AuthorizeAsClient();
        var hotelId = Guid.NewGuid();

        var response = await _client.PostAsync($"/favorites/{hotelId}", null);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var result = await response.Content.ReadFromJsonAsync<FavoriteDto>();
        result.Should().NotBeNull();
        result!.HotelId.Should().Be(hotelId);
        result.UserId.Should().Be(_clientId);
    }

    [Fact]
    public async Task AddFavorite_Duplicate_ShouldReturn409()
    {
        AuthorizeAsClient();
        var hotelId = Guid.NewGuid();

        await _client.PostAsync($"/favorites/{hotelId}", null);
        var response = await _client.PostAsync($"/favorites/{hotelId}", null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var content = await response.Content.ReadAsStringAsync();
        content.Should().Contain("Conflict");
    }

    [Fact]
    public async Task AddFavorite_Unauthenticated_ShouldReturn401()
    {
        ClearAuthorization();

        var response = await _client.PostAsync($"/favorites/{Guid.NewGuid()}", null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RemoveFavorite_AsClient_AfterAdding_ShouldReturn204()
    {
        AuthorizeAsClient();
        var hotelId = Guid.NewGuid();

        await _client.PostAsync($"/favorites/{hotelId}", null);
        var response = await _client.DeleteAsync($"/favorites/{hotelId}");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task RemoveFavorite_NonExistent_ShouldReturn404()
    {
        AuthorizeAsClient();

        var response = await _client.DeleteAsync($"/favorites/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var content = await response.Content.ReadAsStringAsync();
        content.Should().Contain("Not Found");
    }

    [Fact]
    public async Task RemoveFavorite_Unauthenticated_ShouldReturn401()
    {
        ClearAuthorization();

        var response = await _client.DeleteAsync($"/favorites/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetFavorites_AfterAddingAndRemoving_ShouldReturnOnlyRemainingFavorites()
    {
        AuthorizeAsClient();
        var hotelIdKept = Guid.NewGuid();
        var hotelIdRemoved = Guid.NewGuid();

        await _client.PostAsync($"/favorites/{hotelIdKept}", null);
        await _client.PostAsync($"/favorites/{hotelIdRemoved}", null);
        await _client.DeleteAsync($"/favorites/{hotelIdRemoved}");

        var response = await _client.GetAsync("/favorites");
        var result = await response.Content.ReadFromJsonAsync<List<FavoriteDto>>();

        result.Should().NotBeNull();
        result!.Should().Contain(f => f.HotelId == hotelIdKept);
        result.Should().NotContain(f => f.HotelId == hotelIdRemoved);
    }

    [Fact]
    public async Task Tk13_UnknownHotel_IsRejectedWithoutCreatingFavorite()
    {
        AuthorizeAsClient();
        var hotelId = Guid.NewGuid();
        _factory.SupplierGrpcClientMock
            .Setup(s => s.GetHotelSummariesAsync(
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(hotelId)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var response = await _client.PostAsync($"/favorites/{hotelId}", null);

        ((int)response.StatusCode).Should().BeLessThan(500);
        response.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.BadRequest);
        var list = await _client.GetFromJsonAsync<List<FavoriteDto>>("/favorites");
        list.Should().NotContain(f => f.HotelId == hotelId);
    }

    [Fact]
    public async Task AddFavorite_EmptyHotelId_IsRejectedWithoutServerError()
    {
        AuthorizeAsClient();

        var response = await _client.PostAsync($"/favorites/{Guid.Empty}", null);

        ((int)response.StatusCode).Should().BeLessThan(500);
        response.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.BadRequest);
    }
}
