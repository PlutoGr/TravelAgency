using System.Net.Http.Json;
using System.Text.Json;

namespace TravelAgency.TourvisorFake.IntegrationTests;

[Collection("minio")]
public sealed class FullProfileTests
{
    private readonly MinioFixture _minio;

    public FullProfileTests(MinioFixture minio) => _minio = minio;

    [Fact]
    public async Task Tk38_FullProfileCatalogSizes()
    {
        if (!FullEnabled())
            return;

        await using var factory = new FakeApiFactory(_minio, profile: "Full");
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync(TimeSpan.FromMinutes(3));
        (await client.GetFromJsonAsync<JsonElement>("/search/api/v1/operators")).GetArrayLength().Should().Be(100);
        (await client.GetFromJsonAsync<JsonElement>("/search/api/v1/departures")).GetArrayLength().Should().Be(50);
        var countries = await client.GetFromJsonAsync<JsonElement>("/search/api/v1/countries");
        countries.GetArrayLength().Should().Be(60);
        countries.EnumerateArray().Select(x => x.GetProperty("name").GetString()).Should().Contain("Турция");
        (await client.GetFromJsonAsync<JsonElement>("/search/api/v1/regions")).GetArrayLength().Should().Be(1000);
        var ids = new HashSet<int>();
        foreach (var country in countries.EnumerateArray())
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(1));
            var page = 1;
            while (true)
            {
                var response = await client.GetAsync($"/search/api/v1/hotels?countryId={country.GetProperty("id").GetInt32()}&page={page}&limit=1000");
                var items = await response.Content.ReadFromJsonAsync<JsonElement>();
                if (items.GetArrayLength() == 0)
                    break;
                foreach (var hotel in items.EnumerateArray())
                    ids.Add(hotel.GetProperty("id").GetInt32()).Should().BeTrue();
                page++;
            }
        }

        ids.Should().HaveCount(50000);
    }

    [Fact]
    public async Task Tk39_FullProfileUsesRealGeographicNames()
    {
        if (!FullEnabled())
            return;

        await using var factory = new FakeApiFactory(_minio, profile: "Full");
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync(TimeSpan.FromMinutes(3));
        var countries = await client.GetFromJsonAsync<JsonElement>("/search/api/v1/countries");
        countries.EnumerateArray().Select(x => x.GetProperty("name").GetString()).Should().Contain(["Турция", "Египет", "Греция"]);
        var regions = await client.GetFromJsonAsync<JsonElement>("/search/api/v1/regions?countryId=1");
        regions.EnumerateArray().Should().OnlyContain(r => r.GetProperty("countryId").GetInt32() == 1);
        regions.EnumerateArray().Select(r => r.GetProperty("name").GetString()).Should().Contain("Анталья");
        var hotels = await client.GetFromJsonAsync<JsonElement>("/search/api/v1/hotels?countryId=1&limit=20");
        hotels.EnumerateArray().Select(h => h.GetProperty("name").GetString()).Should().NotContain(n => n!.StartsWith("Отель TR"));
        var operators = await client.GetFromJsonAsync<JsonElement>("/search/api/v1/operators");
        operators.EnumerateArray().Select(o => o.GetProperty("name").GetString()).Should().NotContain("Оператор 1");
    }

    [Fact]
    public async Task Tk41_FullProfileHotelDetailsAreStable()
    {
        if (!FullEnabled())
            return;

        await using var factory = new FakeApiFactory(_minio, profile: "Full");
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync(TimeSpan.FromMinutes(3));
        foreach (var id in new[] { 1, 100, 1000, 10000 })
        {
            var first = await client.GetAsync($"/search/api/v1/hotels/{id}");
            first.StatusCode.Should().Be(HttpStatusCode.OK);
            var hotel = await first.Content.ReadFromJsonAsync<JsonElement>();
            hotel.GetProperty("common").GetProperty("description").GetString()!.Length.Should().BeInRange(500, 1500);
            hotel.GetProperty("roomTypes").GetString()!.Split(',', StringSplitOptions.TrimEntries).Length.Should().BeInRange(3, 5);
            hotel.GetProperty("images").GetArrayLength().Should().BeInRange(5, 10);
            (await client.GetStringAsync($"/search/api/v1/hotels/{id}")).Should().Be(await first.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Tk40_FullBroadSearchVolumeAndTiming()
    {
        if (!FullEnabled())
            return;

        await using var factory = new FakeApiFactory(_minio, profile: "Full");
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync(TimeSpan.FromMinutes(3));
        var start = await client.GetFromJsonAsync<JsonElement>(
            "/search/api/v1/tours/search?departureId=1&countryId=1&dateFrom=2026-03-24&dateTo=2026-03-30&nightsFrom=7&nightsTo=7&adults=2&currency=RUB&onlyCharter=false");
        var searchId = start.GetProperty("searchId").GetInt32();
        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        (await client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=10000")).GetArrayLength().Should().Be(0);
        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        (await client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=10000"))
            .EnumerateArray().SelectMany(h => h.GetProperty("tours").EnumerateArray()).Should().NotBeEmpty();
        factory.Clock.Advance(TimeSpan.FromSeconds(8));
        var mid = await client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}/status");
        mid.GetProperty("progress").GetInt32().Should().BeInRange(1, 99);
        factory.Clock.Advance(TimeSpan.FromSeconds(10));
        (await client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}/status")).GetProperty("progress").GetInt32().Should().Be(100);
        var results = await client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=10000");
        var tours = results.EnumerateArray().SelectMany(h => h.GetProperty("tours").EnumerateArray()).ToArray();
        tours.Length.Should().BeInRange(1000, 4000);
        var byOperator = tours.GroupBy(t => t.GetProperty("operator").GetProperty("id").GetInt32()).ToArray();
        byOperator.Should().HaveCount(10);
        byOperator.Should().OnlyContain(g => g.Count() >= 100 && g.Count() <= 400);
    }

    [Fact]
    public async Task Tk73_FullProfileMemoryStaysBounded()
    {
        if (!FullEnabled())
            return;

        await using var factory = new FakeApiFactory(_minio, profile: "Full");
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync(TimeSpan.FromMinutes(3));
        var before = GC.GetTotalMemory(true);
        await client.GetAsync("/search/api/v1/hotels/1");
        var after = GC.GetTotalMemory(false);
        after.Should().BeLessThan(512L * 1024 * 1024);
        before.Should().BeLessThan(512L * 1024 * 1024);
    }

    private static bool FullEnabled() =>
        string.Equals(Environment.GetEnvironmentVariable("TOURVISOR_FAKE_FULL"), "1", StringComparison.Ordinal);
}
