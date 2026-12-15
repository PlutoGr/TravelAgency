using Microsoft.AspNetCore.Http;
using TravelAgency.Media.API.Middleware;
using TravelAgency.Media.Application.Exceptions;

namespace TravelAgency.Media.IntegrationTests;

public class UploadReservationUnavailableTests
{
    [Fact]
    public void ThirdSerializationConflict_Is503()
    {
        var mapper = new MediaExceptionMapper();
        var context = new DefaultHttpContext();
        context.Request.Path = "/media/upload";

        var mapped = mapper.TryMap(
            new UploadReservationUnavailableException("Не удалось зарезервировать загрузку вложения."),
            context,
            out var result);

        mapped.Should().BeTrue();
        result.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
    }
}
