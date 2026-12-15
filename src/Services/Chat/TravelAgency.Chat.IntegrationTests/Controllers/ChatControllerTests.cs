using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using TravelAgency.Chat.IntegrationTests.Helpers;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Controllers;

[Collection("Chat API")]
public class ChatControllerTests
{
    private readonly HttpClient _client;

    public ChatControllerTests(ChatApiFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task GetBookingMessages_IsGone()
    {
        var bookingId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        _client.DefaultRequestHeaders.Authorization = null;
        var anonymous = await _client.GetAsync($"/chat/booking/{bookingId}/messages");
        anonymous.StatusCode.Should().Be(HttpStatusCode.NotFound);

        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken());
        var signedIn = await _client.GetAsync($"/chat/booking/{bookingId}/messages");
        signedIn.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
