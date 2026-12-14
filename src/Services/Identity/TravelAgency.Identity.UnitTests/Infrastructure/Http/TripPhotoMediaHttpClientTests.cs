using System.Net;
using System.Text;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Application.Features.Profile;
using TravelAgency.Identity.Infrastructure.Http;

namespace TravelAgency.Identity.UnitTests.Infrastructure.Http;

public class TripPhotoMediaHttpClientTests
{
    [Fact]
    public async Task Upload_UnreadableImage_ReplacesEnglishTextWithRussian()
    {
        const string body = """
            {"errors":{"FileContent":["File is not a valid image."]}}
            """;
        using var http = new HttpClient(new FixedHandler(HttpStatusCode.BadRequest, body))
        {
            BaseAddress = new Uri("http://media.test/")
        };
        var client = new TripPhotoMediaHttpClient(http);

        var act = () => client.UploadAsync(new MemoryStream([0xFF, 0xD8, 0xFF]), "broken.jpg", "image/jpeg", 3, null);

        var error = await act.Should().ThrowAsync<AppValidationException>();
        error.Which.Errors["FileContent"].Should().Equal(TripPhotoText.ContentMismatch);
    }

    private sealed class FixedHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            return Task.FromResult(response);
        }
    }
}
