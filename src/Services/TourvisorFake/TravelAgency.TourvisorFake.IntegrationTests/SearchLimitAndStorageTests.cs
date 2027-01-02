using System.Net.Http.Json;
using System.Text.Json;
using Amazon.S3.Model;

namespace TravelAgency.TourvisorFake.IntegrationTests;

[Collection("minio")]
public sealed class SearchLimitAndStorageTests
{
    private readonly MinioFixture _minio;

    public SearchLimitAndStorageTests(MinioFixture minio) => _minio = minio;

    [Fact]
    public async Task Tk23_ActiveSearchLimitReturns503AndExpires()
    {
        await using var factory = new FakeApiFactory(_minio, extra: new Dictionary<string, string>
        {
            ["TourvisorFake:SearchRateLimitPerMinute"] = "100000"
        });
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync();
        var url = SearchUrl();
        int lastId = 0;
        for (var i = 0; i < 200; i++)
        {
            var response = await client.GetAsync(url);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            lastId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("searchId").GetInt32();
        }

        var overflow = await client.GetAsync(url);
        overflow.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await overflow.Content.ReadAsStringAsync()).Should().NotContain("searchId");

        factory.Clock.Advance(TimeSpan.FromMinutes(20) + TimeSpan.FromSeconds(1));
        var next = await client.GetAsync(url);
        next.StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync($"/search/api/v1/tours/search/{lastId}/status")).StatusCode.Should().Be(HttpStatusCode.Gone);
        (await client.GetAsync($"/search/api/v1/tours/search/{lastId}?limit=10")).StatusCode.Should().Be(HttpStatusCode.Gone);
    }

    [Fact]
    public async Task Tk53_ConcurrentStartsUploadWithoutDuplicates()
    {
        await using var first = new FakeApiFactory(_minio);
        await using var second = new FakeApiFactory(_minio);
        var t1 = first.CreateClient().WaitUntilReadyAsync();
        var t2 = second.CreateClient().WaitUntilReadyAsync();
        await Task.WhenAll(t1, t2);
        using var s3 = _minio.CreateS3Client();
        var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request
        {
            BucketName = MinioFixture.BucketName,
            Prefix = "tourvisor-fake/"
        });
        listed.S3Objects.Select(x => x.Key).Should().OnlyHaveUniqueItems();
        listed.S3Objects.Should().HaveCount(300);
    }

    [Fact]
    public async Task Tk55_MissingPhotoIsNotServedPartiallyAndRecovers()
    {
        await using var factory = new FakeApiFactory(_minio);
        var client = factory.CreateClient();
        await client.WaitUntilReadyAsync();
        using var s3 = _minio.CreateS3Client();
        var key = "tourvisor-fake/beach-maldives-real-01.jpg";
        await s3.DeleteObjectAsync(MinioFixture.BucketName, key);
        var photo = await client.GetAsync("/photos/beach-maldives-real-01.jpg");
        photo.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await photo.Content.ReadAsByteArrayAsync()).Length.Should().BeLessThan(1000);

        var ready = await client.GetAsync("/health/ready");
        ready.IsSuccessStatusCode.Should().BeFalse();

        var until = DateTime.UtcNow.AddSeconds(30);
        HttpResponseMessage? restored = null;
        while (DateTime.UtcNow < until)
        {
            restored = await client.GetAsync("/photos/beach-maldives-real-01.jpg");
            if (restored.IsSuccessStatusCode)
                break;
            await Task.Delay(300);
        }

        restored!.StatusCode.Should().Be(HttpStatusCode.OK);
        var expected = await File.ReadAllBytesAsync(Path.Combine(FakeApiFactory.PhotoSetDirectory(), "files", "beach-maldives-real-01.jpg"));
        (await restored.Content.ReadAsByteArrayAsync()).Should().Equal(expected);
        (await client.GetAsync("/health/ready")).IsSuccessStatusCode.Should().BeTrue();
    }

    [Fact]
    public async Task Tk61_AbortedPhotoReadDoesNotBreakNextRequest()
    {
        await using var factory = new FakeApiFactory(_minio, extra: new Dictionary<string, string>
        {
            ["TourvisorFake:TestPhotoReadDelayMs"] = "1500"
        });
        var client = factory.CreateClient();
        await client.WaitUntilReadyAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var aborted = async () => await client.GetAsync("/photos/beach-maldives-real-01.jpg", cts.Token);
        await aborted.Should().ThrowAsync<OperationCanceledException>();
        var next = await client.GetAsync("/photos/beach-maldives-real-01.jpg");
        next.StatusCode.Should().Be(HttpStatusCode.OK);
        (await next.Content.ReadAsByteArrayAsync()).Should().NotBeEmpty();
        (await client.GetAsync("/health/live")).IsSuccessStatusCode.Should().BeTrue();
    }

    [Fact]
    public async Task Tk62_RequestTimeoutEndsTheCall()
    {
        await using var factory = new FakeApiFactory(_minio, extra: new Dictionary<string, string>
        {
            ["TourvisorFake:RequestTimeoutSeconds"] = "1",
            ["TourvisorFake:TestRequestDelayMs"] = "5000"
        });
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync();
        var started = DateTime.UtcNow;
        var response = await client.GetAsync("/search/api/v1/departures");
        (DateTime.UtcNow - started).Should().BeLessThan(TimeSpan.FromSeconds(4));
        response.IsSuccessStatusCode.Should().BeFalse();
    }

    [Fact]
    public async Task Tk63_MinioOperationStopsWithinConfiguredTimeout()
    {
        await using var factory = new FakeApiFactory(_minio, extra: new Dictionary<string, string>
        {
            ["TourvisorFake:MinioTimeoutSeconds"] = "1",
            ["TourvisorFake:MinioAttempts"] = "3",
            ["TourvisorFake:TestMinioDelayMs"] = "3000",
            ["TourvisorFake:StartupUploadTimeoutSeconds"] = "8"
        });
        var client = factory.CreateClient();
        (await client.GetAsync("/health/live")).IsSuccessStatusCode.Should().BeTrue();
        await Task.Delay(4000);
        (await client.GetAsync("/health/ready")).IsSuccessStatusCode.Should().BeFalse();
    }

    [Fact]
    public async Task Tk64_StartupUploadStopsAtConfiguredBound()
    {
        await using var factory = new FakeApiFactory(_minio, extra: new Dictionary<string, string>
        {
            ["TourvisorFake:MinioTimeoutSeconds"] = "1",
            ["TourvisorFake:TestMinioDelayMs"] = "3000",
            ["TourvisorFake:StartupUploadTimeoutSeconds"] = "2"
        });
        var client = factory.CreateClient();
        await Task.Delay(3000);
        (await client.GetAsync("/health/ready")).IsSuccessStatusCode.Should().BeFalse();
        var photo = await client.GetAsync("/photos/beach-maldives-real-01.jpg");
        photo.IsSuccessStatusCode.Should().BeFalse();
    }

    [Fact]
    public async Task Tk65_StorageUsesConfiguredPrefixOnly()
    {
        await using var factory = new FakeApiFactory(_minio, extra: new Dictionary<string, string>
        {
            ["Storage:Prefix"] = "tourvisor-fake/"
        });
        var client = factory.CreateClient();
        await client.WaitUntilReadyAsync();
        using var s3 = _minio.CreateS3Client();
        var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request
        {
            BucketName = MinioFixture.BucketName,
            Prefix = "tourvisor-fake/"
        });
        listed.S3Objects.Should().OnlyContain(x => x.Key.StartsWith("tourvisor-fake/", StringComparison.Ordinal));
        var photo = await client.GetAsync("/photos/beach-maldives-real-01.jpg");
        photo.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk81_ExpiredSearchRecordsAreCappedAt200()
    {
        await using var factory = new FakeApiFactory(_minio, extra: new Dictionary<string, string>
        {
            ["TourvisorFake:SearchRateLimitPerMinute"] = "100000"
        });
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync();
        var url = SearchUrl();
        var ids = new List<int>();
        for (var group = 0; group < 3; group++)
        {
            for (var i = 0; i < 200; i++)
            {
                var response = await client.GetAsync(url);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
                ids.Add((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("searchId").GetInt32());
            }

            factory.Clock.Advance(TimeSpan.FromMinutes(20) + TimeSpan.FromSeconds(1));
        }

        (await client.GetAsync($"/search/api/v1/tours/search/{ids[^1]}/status")).StatusCode.Should().Be(HttpStatusCode.Gone);
        (await client.GetAsync($"/search/api/v1/tours/search/{ids[0]}/status")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync($"/search/api/v1/tours/search/{ids[0]}?limit=10")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static string SearchUrl() =>
        "/search/api/v1/tours/search?departureId=1&countryId=1&dateFrom=2026-03-24&dateTo=2026-03-30&nightsFrom=7&nightsTo=7&adults=2&currency=RUB&onlyCharter=false";
}
