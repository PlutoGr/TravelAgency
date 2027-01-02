using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Amazon.S3.Model;

namespace TravelAgency.TourvisorFake.IntegrationTests;

[Collection("minio")]
public sealed class StartupAndBoundsTests
{
    private readonly MinioFixture _minio;

    public StartupAndBoundsTests(MinioFixture minio) => _minio = minio;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Tk4_MissingTokenRefusesStartup(string? token)
    {
        using var factory = new FakeApiFactory(_minio, token: token);
        var act = () => factory.CreateClient();
        act.Should().Throw<Exception>();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("QA")]
    public void Tk69_ForbiddenEnvironmentsRefuseStartup(string environment)
    {
        using var factory = new FakeApiFactory(_minio, environment: environment);
        var act = () => factory.CreateClient();
        act.Should().Throw<Exception>();
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public async Task Tk70_DevelopmentAndTestingBecomeReady(string environment)
    {
        await using var factory = new FakeApiFactory(_minio, environment: environment);
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync();
        var meals = await client.GetFromJsonAsync<JsonElement>("/search/api/v1/meals");
        meals.GetArrayLength().Should().Be(5);
    }

    [Fact]
    public async Task Tk71_StagingStartsWithoutDatabase()
    {
        await using var factory = new FakeApiFactory(_minio, environment: "Staging");
        var client = factory.CreateClient();
        await client.WaitUntilReadyAsync();
        (await client.GetAsync("/health/ready")).IsSuccessStatusCode.Should().BeTrue();
    }

    [Fact]
    public async Task Tk22_RestartClearsSearchState()
    {
        int searchId;
        await using (var factory = new FakeApiFactory(_minio))
        {
            var client = factory.CreateAuthorizedClient();
            await client.WaitUntilReadyAsync();
            var start = await client.GetFromJsonAsync<JsonElement>(
                "/search/api/v1/tours/search?departureId=1&countryId=1&dateFrom=2026-03-24&dateTo=2026-03-30&nightsFrom=7&nightsTo=7&adults=2&currency=RUB&onlyCharter=false");
            searchId = start.GetProperty("searchId").GetInt32();
        }

        await using var restarted = new FakeApiFactory(_minio);
        var again = restarted.CreateAuthorizedClient();
        await again.WaitUntilReadyAsync();
        (await again.GetAsync($"/search/api/v1/tours/search/{searchId}/status")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tk43_RestartKeepsDeterministicCatalogAndOffers()
    {
        async Task<(string Departures, string Hotels, string Details, string Results, string Flights)> Snapshot(FakeApiFactory factory)
        {
            var client = factory.CreateAuthorizedClient();
            await client.WaitUntilReadyAsync();
            var departures = await client.GetStringAsync("/search/api/v1/departures");
            var hotels = await client.GetStringAsync("/search/api/v1/hotels?countryId=1&limit=1000");
            var details = await client.GetStringAsync("/search/api/v1/hotels/1");
            var start = await client.GetFromJsonAsync<JsonElement>(
                "/search/api/v1/tours/search?departureId=1&countryId=1&dateFrom=2026-03-24&dateTo=2026-03-30&nightsFrom=7&nightsTo=7&adults=2&currency=RUB&onlyCharter=false");
            factory.Clock.Advance(TimeSpan.FromMilliseconds(500));
            var searchId = start.GetProperty("searchId").GetInt32();
            var results = await client.GetStringAsync($"/search/api/v1/tours/search/{searchId}?limit=1000");
            var tourId = JsonDocument.Parse(results).RootElement[0].GetProperty("tours")[0].GetProperty("id").GetString();
            var flights = await client.GetStringAsync($"/search/api/v1/tours/{tourId}/flights?currency=RUB");
            return (departures, hotels, details, results, flights);
        }

        await using var first = new FakeApiFactory(_minio);
        var a = await Snapshot(first);
        await using var second = new FakeApiFactory(_minio);
        var b = await Snapshot(second);
        b.Departures.Should().Be(a.Departures);
        b.Hotels.Should().Be(a.Hotels);
        b.Details.Should().Be(a.Details);
        JsonDocument.Parse(b.Results).RootElement.EnumerateArray()
            .SelectMany(h => h.GetProperty("tours").EnumerateArray().Select(t => t.GetProperty("id").GetString()))
            .Should().Equal(JsonDocument.Parse(a.Results).RootElement.EnumerateArray()
                .SelectMany(h => h.GetProperty("tours").EnumerateArray().Select(t => t.GetProperty("id").GetString())));
        b.Flights.Should().Be(a.Flights);
    }

    [Fact]
    public async Task Tk44_ClockShiftMovesDepartureDatesOnly()
    {
        await using var factory = new FakeApiFactory(_minio);
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync();
        var hotelsBefore = await client.GetStringAsync("/search/api/v1/hotels?countryId=1&limit=1000");
        factory.Clock.Advance(TimeSpan.FromDays(1));
        var hotelsAfter = await client.GetStringAsync("/search/api/v1/hotels?countryId=1&limit=1000");
        hotelsAfter.Should().Be(hotelsBefore);
        var dates = await client.GetFromJsonAsync<JsonElement>("/search/api/v1/tours/dates?departureId=1&countryId=1");
        dates[0].GetString().Should().Be("2026-03-12");
    }

    [Fact]
    public async Task Tk52_MissingObjectsAreRestoredWithoutTouchingForeignKeys()
    {
        await using var factory = new FakeApiFactory(_minio);
        var client = factory.CreateClient();
        await client.WaitUntilReadyAsync();
        using var s3 = _minio.CreateS3Client();
        var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = MinioFixture.BucketName, Prefix = "tourvisor-fake/" });
        foreach (var obj in listed.S3Objects.Take(3))
            await s3.DeleteObjectAsync(MinioFixture.BucketName, obj.Key);
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = MinioFixture.BucketName,
            Key = "other-prefix/control.txt",
            ContentBody = "keep"
        });

        await using var restarted = new FakeApiFactory(_minio);
        await restarted.CreateClient().WaitUntilReadyAsync();
        var after = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = MinioFixture.BucketName, Prefix = "tourvisor-fake/" });
        after.S3Objects.Should().HaveCount(300);
        var control = await s3.GetObjectAsync(MinioFixture.BucketName, "other-prefix/control.txt");
        using var reader = new StreamReader(control.ResponseStream);
        (await reader.ReadToEndAsync()).Should().Be("keep");
    }

    [Fact]
    public async Task Tk54_UnavailableMinioKeepsServiceUnready()
    {
        await using var factory = new FakeApiFactory(_minio, serviceUrl: "http://127.0.0.1:1");
        var client = factory.CreateClient();
        (await client.GetAsync("/health/live")).IsSuccessStatusCode.Should().BeTrue();
        (await client.GetAsync("/health/ready")).IsSuccessStatusCode.Should().BeFalse();
        var photo = await client.GetAsync("/photos/beach-maldives-real-01.jpg");
        photo.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tk60_OversizedBodyReturns413()
    {
        await using var factory = new FakeApiFactory(_minio);
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync();
        var content = new ByteArrayContent(new byte[16 * 1024 + 1]);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        var request = new HttpRequestMessage(HttpMethod.Get, "/search/api/v1/departures") { Content = content };
        var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        (await client.GetAsync("/search/api/v1/departures")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk66_HotelCodesAndFieldsAreStable()
    {
        async Task<List<(int Id, string Name, int Stars, int Region, double Lat, double Lon)>> Load()
        {
            await using var factory = new FakeApiFactory(_minio);
            var client = factory.CreateAuthorizedClient();
            await client.WaitUntilReadyAsync();
            var list = new List<(int, string, int, int, double, double)>();
            var countries = await client.GetFromJsonAsync<JsonElement>("/search/api/v1/countries");
            foreach (var country in countries.EnumerateArray())
            {
                var hotels = await client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels?countryId={country.GetProperty("id").GetInt32()}&limit=1000");
                foreach (var hotel in hotels.EnumerateArray())
                {
                    list.Add((
                        hotel.GetProperty("id").GetInt32(),
                        hotel.GetProperty("name").GetString()!,
                        hotel.GetProperty("category").GetInt32(),
                        hotel.GetProperty("region").GetProperty("id").GetInt32(),
                        hotel.GetProperty("common").GetProperty("latitude").GetDouble(),
                        hotel.GetProperty("common").GetProperty("longitude").GetDouble()));
                }
            }

            return list;
        }

        var first = await Load();
        first.Select(x => x.Id).Should().OnlyHaveUniqueItems();
        first.Select(x => x.Name).Distinct().Count().Should().BeGreaterThanOrEqualTo(54);
        var second = await Load();
        second.Should().Equal(first);
    }
}
