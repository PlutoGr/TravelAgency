using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Mvc.Testing;

namespace TravelAgency.TourvisorFake.IntegrationTests;

[Collection("minio")]
public sealed class ReducedProfileTests : IAsyncLifetime
{
    private readonly MinioFixture _minio;
    private FakeApiFactory _factory = null!;
    private HttpClient _client = null!;
    private HttpClient _anon = null!;

    public ReducedProfileTests(MinioFixture minio) => _minio = minio;

    public async Task InitializeAsync()
    {
        _factory = new FakeApiFactory(_minio, extra: new Dictionary<string, string>
        {
            ["TourvisorFake:DictionaryRateLimitPerMinute"] = "100000",
            ["TourvisorFake:SearchRateLimitPerMinute"] = "100000"
        });
        _anon = _factory.CreateClient();
        await _anon.WaitUntilReadyAsync();
        _client = _factory.CreateAuthorizedClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        _anon.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Tk2_HealthAndPrefixAreAvailableWithoutAuth()
    {
        (await _anon.GetAsync("/health/live")).IsSuccessStatusCode.Should().BeTrue();
        (await _anon.GetAsync("/health/ready")).IsSuccessStatusCode.Should().BeTrue();
        var meals = await _client.GetAsync("/search/api/v1/meals");
        meals.StatusCode.Should().Be(HttpStatusCode.OK);
        var settings = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Services", "TourvisorFake", "TravelAgency.TourvisorFake.API", "appsettings.json"));
        settings.Should().Contain("8080");
    }

    [Fact]
    public async Task Tk3_DeparturesMatchSchema()
    {
        var response = await _client.GetAsync("/search/api/v1/departures");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var items = await response.Content.ReadFromJsonAsync<JsonElement>();
        items.GetArrayLength().Should().Be(4);
        foreach (var item in items.EnumerateArray())
        {
            item.GetProperty("id").ValueKind.Should().Be(JsonValueKind.Number);
            item.GetProperty("name").GetString().Should().NotBeNullOrWhiteSpace();
            item.GetProperty("nameGenitive").GetString().Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public async Task Tk6_MealsRequireValidBearer()
    {
        foreach (var header in new string?[] { null, "Token abc", "Bearer ", "Bearer wrong-token" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/search/api/v1/meals");
            if (header is not null)
                request.Headers.TryAddWithoutValidation("Authorization", header);
            var response = await _anon.SendAsync(request);
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            var body = await response.Content.ReadAsStringAsync();
            body.Should().NotContain("RO");
            body.Should().NotContain(FakeApiFactory.TestToken);
        }

        var ok = await _client.GetAsync("/search/api/v1/meals");
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        var meals = await ok.Content.ReadFromJsonAsync<JsonElement>();
        meals.GetArrayLength().Should().Be(5);
    }

    [Fact]
    public async Task Tk7_ProtectedMethodsRejectMissingTokenAndDoNotStartSearch()
    {
        var countryId = await TurkeyIdAsync();
        var hotels = await _anon.GetAsync($"/search/api/v1/hotels?countryId={countryId}");
        hotels.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await hotels.Content.ReadAsStringAsync()).Should().NotContain("latitude");

        var searchUrl = BroadSearchUrl(countryId);
        var search = await _anon.GetAsync(searchUrl);
        search.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await search.Content.ReadAsStringAsync()).Should().NotContain("searchId");

        var started = await StartBroadSearchAsync();
        _factory.Clock.Advance(TimeSpan.FromMilliseconds(500));
        var results = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{started}?limit=1000");
        var tourId = results[0].GetProperty("tours")[0].GetProperty("id").GetString();
        var flights = await _anon.GetAsync($"/search/api/v1/tours/{tourId}/flights?currency=RUB");
        flights.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await flights.Content.ReadAsStringAsync()).Should().NotContain("forward");

        (await _client.GetAsync($"/search/api/v1/hotels?countryId={countryId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync($"/search/api/v1/tours/{tourId}/flights?currency=RUB")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk8_SecretsDoNotAppearInLogsOrBodies()
    {
        var ok = await _client.GetAsync("/search/api/v1/departures");
        var bad = await _anon.GetAsync("/search/api/v1/departures");
        var hotels = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels?countryId={await TurkeyIdAsync()}&limit=1");
        var hotelId = hotels[0].GetProperty("id").GetInt32();
        var details = await _client.GetAsync($"/search/api/v1/hotels/{hotelId}");
        foreach (var body in new[]
                 {
                     await ok.Content.ReadAsStringAsync(),
                     await bad.Content.ReadAsStringAsync(),
                     await details.Content.ReadAsStringAsync()
                 })
        {
            body.Should().NotContain(FakeApiFactory.TestToken);
            body.Should().NotContain(_minio.AccessKey);
            body.Should().NotContain(_minio.SecretKey);
        }
    }

    [Fact]
    public async Task Tk9_DictionaryMethodsReturnSchemaFields()
    {
        var departureId = await MoscowIdAsync();
        var countryId = await TurkeyIdAsync();
        var currency = (await _client.GetFromJsonAsync<JsonElement>("/search/api/v1/currencies"))[0].GetProperty("id").GetString();

        (await _client.GetAsync("/search/api/v1/countries")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync("/search/api/v1/regions")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync("/search/api/v1/operators")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync("/search/api/v1/meals")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync($"/search/api/v1/arrivals?departureId={departureId}&onlyCharter=false")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync("/search/api/v1/subregions")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync("/search/api/v1/currencies")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync($"/search/api/v1/currencies/{currency}/rates")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync($"/search/api/v1/hotel-types?countryId={countryId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync("/search/api/v1/hotel-group-services")).StatusCode.Should().Be(HttpStatusCode.OK);
        var dates = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/dates?departureId={departureId}&countryId={countryId}");
        dates.GetArrayLength().Should().BeGreaterThan(0);
        dates[0].ValueKind.Should().Be(JsonValueKind.String);
    }

    [Fact]
    public async Task Tk10_MissingRequiredParametersReturn400()
    {
        var tourId = await AnyTourIdAsync();
        string[] urls =
        [
            "/search/api/v1/arrivals?onlyCharter=false",
            "/search/api/v1/arrivals?departureId=1",
            "/search/api/v1/hotel-types",
            "/search/api/v1/tours/dates?countryId=1",
            "/search/api/v1/tours/dates?departureId=1",
            "/search/api/v1/hotels",
            $"/search/api/v1/tours/{tourId}",
            $"/search/api/v1/tours/{tourId}/flights"
        ];
        foreach (var url in urls)
        {
            var response = await _client.GetAsync(url);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, url);
            var body = await response.Content.ReadAsStringAsync();
            body.Should().NotContain("\"tours\"");
            body.Should().NotContain("roomTypes");
        }
    }

    [Fact]
    public async Task Tk11_UnknownObjectsReturn404()
    {
        var hotels = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels?countryId={await TurkeyIdAsync()}&limit=1");
        var hotelId = hotels[0].GetProperty("id").GetInt32();
        (await _client.GetAsync("/search/api/v1/hotels/999999")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.GetAsync($"/search/api/v1/hotels/{hotelId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync("/search/api/v1/currencies/ZZZ/rates")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.GetAsync("/search/api/v1/hotels?countryId=9999")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tk12_HotelPagesAreStableAndComplete()
    {
        var countryId = await TurkeyIdAsync();
        var first = await _client.GetAsync($"/search/api/v1/hotels?countryId={countryId}");
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstItems = await first.Content.ReadFromJsonAsync<JsonElement>();
        firstItems.GetArrayLength().Should().BeLessThanOrEqualTo(20);
        var total = int.Parse(first.Headers.GetValues("X-Total-Count").Single());
        var pages = int.Parse(first.Headers.GetValues("X-Total-Pages").Single());
        pages.Should().Be((int)Math.Ceiling(total / 20.0));

        var ids = new List<int>();
        for (var page = 1; page <= pages; page++)
        {
            var response = await _client.GetAsync($"/search/api/v1/hotels?countryId={countryId}&page={page}&limit=20");
            var items = await response.Content.ReadFromJsonAsync<JsonElement>();
            ids.AddRange(items.EnumerateArray().Select(x => x.GetProperty("id").GetInt32()));
        }

        ids.Should().HaveCount(total);
        ids.Should().OnlyHaveUniqueItems();
        var again = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels?countryId={countryId}&page=1&limit=20");
        again.EnumerateArray().Select(x => x.GetProperty("id").GetInt32())
            .Should().Equal(ids.Take(again.GetArrayLength()));
    }

    [Fact]
    public async Task Tk13_HotelLimitAndPageBounds()
    {
        var countryId = await TurkeyIdAsync();
        var one = await _client.GetAsync($"/search/api/v1/hotels?countryId={countryId}&page=1&limit=1");
        var oneItems = await one.Content.ReadFromJsonAsync<JsonElement>();
        oneItems.GetArrayLength().Should().Be(1);
        var total = int.Parse(one.Headers.GetValues("X-Total-Count").Single());
        int.Parse(one.Headers.GetValues("X-Total-Pages").Single()).Should().Be(total);
        var again = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels?countryId={countryId}&page=1&limit=1");
        again[0].GetProperty("id").GetInt32().Should().Be(oneItems[0].GetProperty("id").GetInt32());

        var after = await _client.GetAsync($"/search/api/v1/hotels?countryId={countryId}&page={total + 1}&limit=1");
        after.StatusCode.Should().Be(HttpStatusCode.OK);
        (await after.Content.ReadFromJsonAsync<JsonElement>()).GetArrayLength().Should().Be(0);
        int.Parse(after.Headers.GetValues("X-Total-Count").Single()).Should().Be(total);

        var all = await _client.GetAsync($"/search/api/v1/hotels?countryId={countryId}&page=1&limit=1000");
        all.StatusCode.Should().Be(HttpStatusCode.OK);
        (await all.Content.ReadFromJsonAsync<JsonElement>()).GetArrayLength().Should().Be(total);

        foreach (var url in new[]
                 {
                     $"/search/api/v1/hotels?countryId={countryId}&limit=1001",
                     $"/search/api/v1/hotels?countryId={countryId}&limit=0",
                     $"/search/api/v1/hotels?countryId={countryId}&limit=-1",
                     $"/search/api/v1/hotels?countryId={countryId}&page=0&limit=20"
                 })
        {
            var response = await _client.GetAsync(url);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await response.Content.ReadAsStringAsync()).Should().NotContain("latitude");
        }
    }

    [Fact]
    public async Task Tk14_HotelFiltersApply()
    {
        var countryId = await TurkeyIdAsync();
        var regions = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/regions?countryId={countryId}");
        var regionId = regions[0].GetProperty("id").GetInt32();
        await AssertHotelFilter($"/search/api/v1/hotels?countryId={countryId}&regionId={regionId}&limit=1000", h => h.GetProperty("region").GetProperty("id").GetInt32() == regionId);
        await AssertHotelFilter($"/search/api/v1/hotels?countryId={countryId}&category=5&limit=1000", h => h.GetProperty("category").GetInt32() >= 5);
        await AssertHotelFilter($"/search/api/v1/hotels?countryId={countryId}&types=1&limit=1000", h => h.GetProperty("type").GetInt32() == 1);
        await AssertHotelFilter($"/search/api/v1/hotels?countryId={countryId}&rating=4&limit=1000", h => h.GetProperty("rating").GetDouble() >= 4);
    }

    [Fact]
    public async Task Tk15_DepartureAndCountryFilters()
    {
        (await _client.GetAsync("/search/api/v1/departures?departureCountryId=1")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync("/search/api/v1/departures?departureCountryId=6")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var moscow = await MoscowIdAsync();
        (await _client.GetAsync($"/search/api/v1/countries?departureId={moscow}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk16_SearchStartsWithZeroProgress()
    {
        var searchId = await StartBroadSearchAsync();
        searchId.Should().BeGreaterThan(0);
        var status = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}/status");
        status.GetProperty("progress").GetInt32().Should().Be(0);
        var results = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1000");
        results.GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Tk17_ReducedSearchProgressIsMonotonic()
    {
        var searchId = await StartBroadSearchAsync();
        _factory.Clock.Advance(TimeSpan.FromMilliseconds(99));
        (await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1000")).GetArrayLength().Should().Be(0);

        _factory.Clock.Advance(TimeSpan.FromMilliseconds(1));
        var status = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}/status?operatorStatus=false");
        status.GetProperty("searchId").GetInt32().Should().Be(searchId);
        status.GetProperty("progress").GetInt32().Should().BeInRange(1, 99);
        status.GetProperty("timePassed").GetInt32().Should().BeGreaterThanOrEqualTo(0);
        (await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1000"))
            .EnumerateArray().SelectMany(h => h.GetProperty("tours").EnumerateArray()).Should().NotBeEmpty();

        var last = status.GetProperty("progress").GetInt32();
        for (var i = 0; i < 5; i++)
        {
            _factory.Clock.Advance(TimeSpan.FromMilliseconds(100));
            var next = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}/status");
            var progress = next.GetProperty("progress").GetInt32();
            progress.Should().BeGreaterThanOrEqualTo(last);
            last = progress;
        }

        _factory.Clock.Advance(TimeSpan.FromMilliseconds(500));
        (await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}/status"))
            .GetProperty("progress").GetInt32().Should().Be(100);
    }

    [Fact]
    public async Task Tk18_SearchResultsAccumulateWithoutDuplicates()
    {
        var searchId = await StartBroadSearchAsync();
        _factory.Clock.Advance(TimeSpan.FromMilliseconds(100));
        var first = await ReadTourIds(searchId);
        first.Should().NotBeEmpty();
        var second = await ReadTourIds(searchId);
        second.Should().Contain(first);
        second.Should().OnlyHaveUniqueItems();

        _factory.Clock.Advance(TimeSpan.FromMilliseconds(500));
        var done = await ReadTourIds(searchId);
        done.Count.Should().BeInRange(20, 40);
        (await ReadTourIds(searchId)).Should().Equal(done);
    }

    [Fact]
    public async Task Tk19_SearchLimitCountsHotels()
    {
        var searchId = await CompletedBroadSearchAsync();
        var all = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=10000");
        all.GetArrayLength().Should().BeGreaterThan(1);
        var one = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1");
        one.GetArrayLength().Should().Be(1);
        one[0].GetProperty("tours").GetArrayLength().Should().BeGreaterThan(0);

        foreach (var limit in new[] { all.GetArrayLength(), 1000, 2000, 4000, 8000, 10000 })
        {
            var response = await _client.GetAsync($"/search/api/v1/tours/search/{searchId}?limit={limit}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetArrayLength().Should().Be(all.GetArrayLength());
        }

        foreach (var limit in new[] { 10001, 0, -1 })
        {
            var response = await _client.GetAsync($"/search/api/v1/tours/search/{searchId}?limit={limit}");
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task Tk20_UnknownSearchReturns404()
    {
        var status = await _client.GetAsync("/search/api/v1/tours/search/999999/status");
        var results = await _client.GetAsync("/search/api/v1/tours/search/999999?limit=10");
        status.StatusCode.Should().Be(HttpStatusCode.NotFound);
        results.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await status.Content.ReadAsStringAsync()).Should().Contain("Поисковый запрос не найден");
    }

    [Fact]
    public async Task Tk21_SearchExpiresAfterTwentyMinutes()
    {
        var searchId = await CompletedBroadSearchAsync();
        _factory.Clock.Advance(TimeSpan.FromMinutes(19) + TimeSpan.FromSeconds(59));
        (await _client.GetAsync($"/search/api/v1/tours/search/{searchId}/status")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync($"/search/api/v1/tours/search/{searchId}?limit=10")).StatusCode.Should().Be(HttpStatusCode.OK);
        _factory.Clock.Advance(TimeSpan.FromSeconds(2));
        var status = await _client.GetAsync($"/search/api/v1/tours/search/{searchId}/status");
        var results = await _client.GetAsync($"/search/api/v1/tours/search/{searchId}?limit=10");
        status.StatusCode.Should().Be(HttpStatusCode.Gone);
        results.StatusCode.Should().Be(HttpStatusCode.Gone);
        (await status.Content.ReadAsStringAsync()).Should().Contain("Ответ более недоступен");
    }

    [Fact]
    public async Task Tk24_DateRangeBounds()
    {
        var today = Today();
        (await StartSearchRaw(today.AddDays(10), today.AddDays(31))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StartSearchRaw(today.AddDays(10), today.AddDays(32))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StartSearchRaw(today.AddDays(12), today.AddDays(10))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk25_NightBounds()
    {
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), 1, 1)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), 28, 28)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), 1, 11)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), 1, 12)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), 0, 7)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), 7, 29)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), 8, 7)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk26_AdultsAndChildrenBounds()
    {
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), adults: 1)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), adults: 6)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), adults: 0)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), adults: 7)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), childs: "0,17,5")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), childs: "1,2,3,4")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StartSearchRaw(Today().AddDays(14), Today().AddDays(20), childs: "18")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk27_HotelIdsLimit()
    {
        var hotels = await AllHotelIdsAsync();
        var thirty = string.Join("&", hotels.Take(30).Select(id => "hotelIds=" + id));
        var thirtyOne = string.Join("&", hotels.Take(31).Select(id => "hotelIds=" + id));
        (await _client.GetAsync(BroadSearchUrl(await TurkeyIdAsync()) + "&" + thirty)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync(BroadSearchUrl(await TurkeyIdAsync()) + "&" + thirtyOne)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk28_RequiredSearchParameters()
    {
        var url = BroadSearchUrl(await TurkeyIdAsync());
        (await _client.GetAsync(url.Replace("departureId=" + await MoscowIdAsync() + "&", ""))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _client.GetAsync(url.Replace("&currency=RUB", ""))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _client.GetAsync(url.Replace("&onlyCharter=false", ""))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _client.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk29_BroadReducedSearchVolumeAndCurrency()
    {
        var searchId = await CompletedBroadSearchAsync();
        var results = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1000");
        var tours = results.EnumerateArray().SelectMany(h => h.GetProperty("tours").EnumerateArray()).ToArray();
        tours.Length.Should().BeInRange(20, 40);
        tours.Select(t => t.GetProperty("id").GetString()).Should().OnlyHaveUniqueItems();
        tours.Should().OnlyContain(t => t.GetProperty("currency").GetString() == "RUB");
    }

    [Fact]
    public async Task Tk30_SearchFiltersHonourOfferFields()
    {
        var searchId = await CompletedBroadSearchAsync();
        var results = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1000");
        var hotel = results[0];
        var tour = hotel.GetProperty("tours")[0];
        var hotelId = hotel.GetProperty("id").GetInt32();
        var filtered = await CompletedSearchAsync(BroadSearchUrl(await TurkeyIdAsync()) + "&hotelIds=" + hotelId);
        filtered.EnumerateArray().Should().OnlyContain(h => h.GetProperty("id").GetInt32() == hotelId);
        filtered.GetArrayLength().Should().BeGreaterThan(0);

        var empty = await CompletedSearchAsync(BroadSearchUrl(await TurkeyIdAsync()) + "&priceTo=1");
        empty.GetArrayLength().Should().Be(0);

        var mealId = tour.GetProperty("meal").GetProperty("id").GetInt32();
        var byMeal = await CompletedSearchAsync(BroadSearchUrl(await TurkeyIdAsync()) + "&meal=" + mealId);
        byMeal.EnumerateArray().SelectMany(h => h.GetProperty("tours").EnumerateArray())
            .Should().OnlyContain(t => t.GetProperty("meal").GetProperty("id").GetInt32() >= mealId);
        byMeal.GetArrayLength().Should().BeGreaterThan(0);

        var operatorId = tour.GetProperty("operator").GetProperty("id").GetInt32();
        var byOperator = await CompletedSearchAsync(BroadSearchUrl(await TurkeyIdAsync()) + "&operatorIds=" + operatorId);
        byOperator.EnumerateArray().SelectMany(h => h.GetProperty("tours").EnumerateArray())
            .Should().OnlyContain(t => t.GetProperty("operator").GetProperty("id").GetInt32() == operatorId);

        var regionId = hotel.GetProperty("region").GetProperty("id").GetInt32();
        var byRegion = await CompletedSearchAsync(BroadSearchUrl(await TurkeyIdAsync()) + "&regionIds=" + regionId);
        byRegion.EnumerateArray().Should().OnlyContain(h => h.GetProperty("region").GetProperty("id").GetInt32() == regionId);

        var price = tour.GetProperty("price").GetInt32();
        var byPrice = await CompletedSearchAsync(BroadSearchUrl(await TurkeyIdAsync()) + "&priceFrom=" + price + "&priceTo=" + price);
        byPrice.EnumerateArray().SelectMany(h => h.GetProperty("tours").EnumerateArray())
            .Should().OnlyContain(t => t.GetProperty("price").GetInt32() == price);
        byPrice.GetArrayLength().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task SearchHonoursDateNightAndCharterFilters()
    {
        var from = Today().AddDays(14);
        var to = from.AddDays(6);
        var start = await _client.GetFromJsonAsync<JsonElement>(
            $"/search/api/v1/tours/search?departureId={await MoscowIdAsync()}&countryId={await TurkeyIdAsync()}&dateFrom={from:yyyy-MM-dd}&dateTo={to:yyyy-MM-dd}&nightsFrom=7&nightsTo=10&adults=2&currency=RUB&onlyCharter=true");
        var searchId = start.GetProperty("searchId").GetInt32();
        _factory.Clock.Advance(TimeSpan.FromMilliseconds(500));
        var results = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1000");
        var tours = results.EnumerateArray().SelectMany(h => h.GetProperty("tours").EnumerateArray()).ToArray();
        tours.Should().NotBeEmpty();
        tours.Select(t => t.GetProperty("date").GetString()).Distinct().Should().HaveCountGreaterThan(1);
        tours.Should().OnlyContain(t =>
            DateOnly.Parse(t.GetProperty("date").GetString()!) >= from
            && DateOnly.Parse(t.GetProperty("date").GetString()!) <= to);
        tours.Select(t => t.GetProperty("nights").GetInt32()).Distinct().Should().HaveCountGreaterThan(1);
        tours.Should().OnlyContain(t => t.GetProperty("nights").GetInt32() >= 7 && t.GetProperty("nights").GetInt32() <= 10);
        tours.Should().OnlyContain(t => t.GetProperty("isCharter").GetBoolean());

        (await _client.GetAsync(BroadSearchUrl(await TurkeyIdAsync()) + "&meal=abc")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _client.GetAsync(BroadSearchUrl(await TurkeyIdAsync()) + "&priceFrom=nope")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _client.GetAsync(BroadSearchUrl(await TurkeyIdAsync()) + "&onlyDirect=maybe")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var rub = await _client.GetFromJsonAsync<JsonElement>("/search/api/v1/currencies/RUB/rates");
        var usd = await _client.GetFromJsonAsync<JsonElement>("/search/api/v1/currencies/USD/rates");
        rub[0].GetProperty("usd").GetDouble().Should().NotBe(usd[0].GetProperty("usd").GetDouble());
    }

    [Fact]
    public async Task Tk31_TourDetailsMatchSearchOffer()
    {
        var searchId = await CompletedBroadSearchAsync();
        var results = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1000");
        var checkedCount = 0;
        var ids = new HashSet<string>();
        foreach (var hotel in results.EnumerateArray())
        {
            foreach (var tour in hotel.GetProperty("tours").EnumerateArray())
            {
                var id = tour.GetProperty("id").GetString()!;
                id.Should().MatchRegex("^[0-9]+$");
                int.Parse(id).Should().BeLessThanOrEqualTo(int.MaxValue);
                ids.Add(id).Should().BeTrue();
                if (checkedCount >= 10)
                    continue;
                var details = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/{id}?currency=RUB");
                details.GetProperty("hotel").GetProperty("id").GetInt32().Should().Be(hotel.GetProperty("id").GetInt32());
                details.GetProperty("operator").GetProperty("id").GetInt32().Should().Be(tour.GetProperty("operator").GetProperty("id").GetInt32());
                details.GetProperty("price").GetInt32().Should().Be(tour.GetProperty("price").GetInt32());
                details.GetProperty("currency").GetString().Should().Be("RUB");
                details.GetProperty("roomId").GetInt32().Should().Be(tour.GetProperty("roomId").GetInt32());
                details.GetProperty("roomType").GetString().Should().Be(tour.GetProperty("roomType").GetString());
                checkedCount++;
            }
        }
    }

    [Fact]
    public async Task Tk32_TourAndFlightsAreRepeatable()
    {
        var tourId = await AnyTourIdAsync();
        var tour1 = await _client.GetStringAsync($"/search/api/v1/tours/{tourId}?currency=RUB");
        var tour2 = await _client.GetStringAsync($"/search/api/v1/tours/{tourId}?currency=RUB");
        tour2.Should().Be(tour1);
        var flights1 = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/{tourId}/flights?currency=RUB");
        var flights2 = await _client.GetStringAsync($"/search/api/v1/tours/{tourId}/flights?currency=RUB");
        flights2.Should().Be(await _client.GetStringAsync($"/search/api/v1/tours/{tourId}/flights?currency=RUB"));
        flights1.TryGetProperty("flights", out _).Should().BeTrue();
        flights1.TryGetProperty("info", out _).Should().BeTrue();
        (await _client.GetAsync("/search/api/v1/tours/1999999999?currency=RUB")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.GetAsync("/search/api/v1/tours/1999999999/flights?currency=RUB")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tk33_FlightsCoverConfirmedPriceChangedAndUnavailable()
    {
        var searchId = await CompletedBroadSearchAsync();
        var ids = await ReadTourIds(searchId);
        var same = false;
        var changed = false;
        var unavailable = false;
        foreach (var id in ids)
        {
            var tour = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/{id}?currency=RUB");
            var flights = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/{id}/flights?currency=RUB");
            var again = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/{id}/flights?currency=RUB");
            if (flights.GetProperty("info").GetProperty("flags").GetProperty("noFlight").GetBoolean()
                || (flights.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object))
            {
                unavailable = true;
                again.GetProperty("info").GetProperty("flags").GetProperty("noFlight").GetBoolean().Should().BeTrue();
                continue;
            }

            var flightPrice = flights.GetProperty("flights")[0].GetProperty("price").GetProperty("value").GetDouble();
            if (Math.Abs(flightPrice - tour.GetProperty("price").GetInt32()) < 0.1)
                same = true;
            else
                changed = true;
        }

        same.Should().BeTrue();
        changed.Should().BeTrue();
        unavailable.Should().BeTrue();
    }

    [Fact]
    public async Task Tk34_HotsAndRoomsAreNotImplemented()
    {
        (await _client.GetAsync("/search/api/v1/tours/hots")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.GetAsync("/search/api/v1/rooms?ids=1")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tk35_ReducedProfileSizes()
    {
        (await _client.GetFromJsonAsync<JsonElement>("/search/api/v1/operators")).GetArrayLength().Should().Be(10);
        var departures = await _client.GetFromJsonAsync<JsonElement>("/search/api/v1/departures");
        departures.GetArrayLength().Should().Be(4);
        departures.EnumerateArray().Select(x => x.GetProperty("name").GetString()).Should().Contain("Москва");
        var countries = await _client.GetFromJsonAsync<JsonElement>("/search/api/v1/countries");
        countries.GetArrayLength().Should().Be(5);
        countries.EnumerateArray().Select(x => x.GetProperty("name").GetString()).Should().Contain("Турция");
        (await _client.GetFromJsonAsync<JsonElement>("/search/api/v1/regions")).GetArrayLength().Should().Be(10);
        (await AllHotelIdsAsync()).Should().HaveCount(60);
        var meals = await _client.GetFromJsonAsync<JsonElement>("/search/api/v1/meals");
        meals.EnumerateArray().Select(x => x.GetProperty("name").GetString()).Should().Equal("RO", "BB", "HB", "FB", "AI");
    }

    [Fact]
    public async Task Tk36_HotelDetailsHaveDescriptionRoomsAndPhotos()
    {
        foreach (var id in await AllHotelIdsAsync())
        {
            var hotel = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels/{id}");
            var description = hotel.GetProperty("common").GetProperty("description").GetString()!;
            description.Length.Should().BeInRange(500, 1500);
            hotel.GetProperty("roomTypes").ValueKind.Should().Be(JsonValueKind.String);
            hotel.GetProperty("roomTypes").GetString()!.Split(',', StringSplitOptions.TrimEntries).Length.Should().BeInRange(3, 5);
            var images = hotel.GetProperty("images").EnumerateArray().Select(x => x.GetString()).ToArray();
            images.Length.Should().BeInRange(5, 10);
            images.Should().OnlyHaveUniqueItems();
            hotel.GetProperty("common").GetProperty("latitude").GetDouble().Should().NotBe(0);
            hotel.GetProperty("common").GetProperty("longitude").GetDouble().Should().NotBe(0);
        }
    }

    [Fact]
    public async Task Tk37_AllHolidayTypesAndMealsAppear()
    {
        var types = new HashSet<int>();
        foreach (var id in await AllHotelIdsAsync())
        {
            var hotel = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels/{id}");
            types.Add(hotel.GetProperty("type").GetInt32());
            hotel.GetProperty("images").GetArrayLength().Should().BeGreaterThan(0);
        }

        types.Should().BeEquivalentTo([1, 2, 3, 4, 5]);
        var searchId = await CompletedBroadSearchAsync();
        var results = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1000");
        var meals = results.EnumerateArray().SelectMany(h => h.GetProperty("tours").EnumerateArray())
            .Select(t => t.GetProperty("meal").GetProperty("name").GetString())
            .ToHashSet();
        meals.Should().Contain(["RO", "BB", "HB", "FB", "AI"]);
    }

    [Fact]
    public async Task Tk42_RoomIdMatchesHotelRoomTypes()
    {
        var searchId = await CompletedBroadSearchAsync();
        var results = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1000");
        var hotel = results[0];
        var tour = hotel.GetProperty("tours")[0];
        var details = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels/{hotel.GetProperty("id").GetInt32()}");
        details.GetProperty("roomTypes").ValueKind.Should().Be(JsonValueKind.String);
        details.GetProperty("roomTypes").GetString().Should().Contain(tour.GetProperty("roomType").GetString());
    }

    [Fact]
    public async Task Tk45_PhotoBytesMatchLocalFileWithoutRedirect()
    {
        var hotelId = (await AllHotelIdsAsync())[0];
        var hotel = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels/{hotelId}");
        var url = hotel.GetProperty("images")[0].GetString()!;
        url.Should().Contain("/photos/");
        url.Should().NotContain("wikimedia");
        url.Should().NotContain(_minio.ServiceUrl);
        var response = await _anon.GetAsync(new Uri(url).PathAndQuery);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.Location.Should().BeNull();
        var fileName = Path.GetFileName(new Uri(url).AbsolutePath);
        var expected = await File.ReadAllBytesAsync(Path.Combine(FakeApiFactory.PhotoSetDirectory(), "files", fileName));
        (await response.Content.ReadAsByteArrayAsync()).Should().Equal(expected);
    }

    [Fact]
    public async Task Tk46_PhotoAddressesAreStableAndHostLocal()
    {
        var hotels = await AllHotelIdsAsync();
        var first = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels/{hotels[0]}");
        var second = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels/{hotels[1]}");
        var a = first.GetProperty("images").EnumerateArray().Select(x => x.GetString()!).ToArray();
        var b = second.GetProperty("images").EnumerateArray().Select(x => x.GetString()!).ToArray();
        a.Should().NotEqual(b);
        foreach (var url in a.Concat(b))
        {
            url.Should().StartWith(_client.BaseAddress!.GetLeftPart(UriPartial.Authority));
            Path.GetFileName(new Uri(url).AbsolutePath).Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public async Task Tk47_UnknownAndTraversalPhotoNamesReturn404()
    {
        foreach (var url in new[]
                 {
                     "/photos/missing-file.jpg",
                     "/photos/../manifest.json",
                     "/photos/%2e%2e/manifest.json",
                     "/photos/not-in-manifest.jpg",
                     "/photos",
                     "/search/api/v1"
                 })
        {
            var response = await _anon.GetAsync(url);
            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await response.Content.ReadAsStringAsync()).Should().NotContain("beach-");
        }
    }

    [Fact]
    public async Task Tk48_HotelPhotosMatchHolidayTypeAndIncludeRealPhoto()
    {
        var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(FakeApiFactory.PhotoSetDirectory(), "manifest.json")));
        var byName = manifest.RootElement.GetProperty("files").EnumerateArray()
            .ToDictionary(x => x.GetProperty("fileName").GetString()!, x => x);
        foreach (var id in await AllHotelIdsAsync())
        {
            var hotel = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/hotels/{id}");
            var type = hotel.GetProperty("type").GetInt32();
            var holiday = type switch
            {
                1 => "пляжи",
                2 => "горнолыжные курорты",
                3 => "города",
                4 => "природа",
                _ => "санатории"
            };
            var files = hotel.GetProperty("images").EnumerateArray()
                .Select(x => Path.GetFileName(new Uri(x.GetString()!).AbsolutePath)!)
                .ToArray();
            files.Should().OnlyContain(f => byName[f].GetProperty("holidayType").GetString() == holiday);
            files.Should().Contain(f => byName[f].GetProperty("kind").GetString() == "real");
        }
    }

    [Fact]
    public async Task Tk51_StartupUploadsExactlyManifestObjects()
    {
        using var s3 = _minio.CreateS3Client();
        var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request
        {
            BucketName = MinioFixture.BucketName,
            Prefix = "tourvisor-fake/"
        });
        listed.S3Objects.Should().HaveCount(300);
        var sample = listed.S3Objects[0];
        var obj = await s3.GetObjectAsync(MinioFixture.BucketName, sample.Key);
        using var ms = new MemoryStream();
        await obj.ResponseStream.CopyToAsync(ms);
        var local = await File.ReadAllBytesAsync(Path.Combine(FakeApiFactory.PhotoSetDirectory(), "files", Path.GetFileName(sample.Key)));
        ms.ToArray().Should().Equal(local);
    }

    [Fact]
    public async Task Tk56_DictionaryRateLimit()
    {
        await using var factory = new FakeApiFactory(_minio);
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync();
        for (var i = 0; i < 120; i++)
            (await client.GetAsync("/search/api/v1/departures")).StatusCode.Should().Be(HttpStatusCode.OK);
        var limited = await client.GetAsync("/search/api/v1/departures");
        limited.StatusCode.Should().Be((HttpStatusCode)429);
        limited.Headers.RetryAfter.Should().NotBeNull();
        factory.Clock.Advance(TimeSpan.FromSeconds(60));
        (await client.GetAsync("/search/api/v1/departures")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk57_SearchRateLimit()
    {
        await using var factory = new FakeApiFactory(_minio);
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync();
        var searchId = await StartBroadSearchAsync(client);
        for (var i = 0; i < 299; i++)
            (await client.GetAsync($"/search/api/v1/tours/search/{searchId}/status")).StatusCode.Should().Be(HttpStatusCode.OK);
        var limited = await client.GetAsync($"/search/api/v1/tours/search/{searchId}/status");
        limited.StatusCode.Should().Be((HttpStatusCode)429);
        limited.Headers.RetryAfter.Should().NotBeNull();
        factory.Clock.Advance(TimeSpan.FromSeconds(60));
        (await client.GetAsync($"/search/api/v1/tours/search/{searchId}/status")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk58_RateWindowsAreIndependent()
    {
        await using var factory = new FakeApiFactory(_minio);
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync();
        var searchId = await StartBroadSearchAsync(client);
        for (var i = 0; i < 120; i++)
            await client.GetAsync("/search/api/v1/departures");
        (await client.GetAsync($"/search/api/v1/tours/search/{searchId}/status")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk59_ConcurrentDictionaryRequestsRespectLimit()
    {
        await using var factory = new FakeApiFactory(_minio);
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync();
        var tasks = Enumerable.Range(0, 150).Select(_ => client.GetAsync("/search/api/v1/meals")).ToArray();
        var responses = await Task.WhenAll(tasks);
        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(120);
        responses.Count(r => (int)r.StatusCode == 429).Should().Be(30);
        responses.Where(r => (int)r.StatusCode == 429).Should().OnlyContain(r => r.Headers.RetryAfter != null);
    }

    [Fact]
    public async Task Tk68_NoDailyBudgetOnFakeServer()
    {
        await using var factory = new FakeApiFactory(_minio);
        var client = factory.CreateAuthorizedClient();
        await client.WaitUntilReadyAsync();
        for (var i = 0; i < 12; i++)
        {
            var response = await client.GetAsync(BroadSearchUrl(await TurkeyIdAsync(client)));
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Tk76_StatusSupportsOperatorStatus()
    {
        var searchId = await CompletedBroadSearchAsync();
        var basic = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}/status");
        basic.TryGetProperty("searchId", out _).Should().BeTrue();
        basic.TryGetProperty("status", out _).Should().BeTrue();
        basic.TryGetProperty("progress", out _).Should().BeTrue();
        basic.TryGetProperty("minPrice", out _).Should().BeTrue();
        basic.TryGetProperty("timePassed", out _).Should().BeTrue();
        var extended = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}/status?operatorStatus=true");
        extended.GetProperty("operatorStatus").GetArrayLength().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Tk77_SearchResultsRequireLimit()
    {
        var searchId = await CompletedBroadSearchAsync();
        var response = await _client.GetAsync($"/search/api/v1/tours/search/{searchId}");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().NotContain("\"tours\"");
    }

    [Fact]
    public async Task Tk78_SearchResultFields()
    {
        var searchId = await CompletedBroadSearchAsync();
        var results = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1000");
        var hotel = results[0];
        foreach (var name in new[] { "id", "name", "country", "region", "price", "currency", "tours" })
            hotel.TryGetProperty(name, out _).Should().BeTrue(name);
        var tour = hotel.GetProperty("tours")[0];
        tour.GetProperty("id").ValueKind.Should().Be(JsonValueKind.String);
        foreach (var name in new[] { "price", "currency", "meal", "operator", "roomId", "roomType", "nights", "date" })
            tour.TryGetProperty(name, out _).Should().BeTrue(name);
        tour.GetProperty("meal").TryGetProperty("name", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Tk79_CurrenciesAndRates()
    {
        var currencies = await _client.GetFromJsonAsync<JsonElement>("/search/api/v1/currencies");
        currencies[0].GetProperty("id").ValueKind.Should().Be(JsonValueKind.String);
        currencies[0].GetProperty("name").ValueKind.Should().Be(JsonValueKind.String);
        var rates = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/currencies/{currencies[0].GetProperty("id").GetString()}/rates");
        rates[0].TryGetProperty("operator", out _).Should().BeTrue();
        rates[0].TryGetProperty("usd", out _).Should().BeTrue();
        rates[0].TryGetProperty("eur", out _).Should().BeTrue();
    }

    private async Task AssertHotelFilter(string url, Func<JsonElement, bool> predicate)
    {
        var response = await _client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var items = await response.Content.ReadFromJsonAsync<JsonElement>();
        items.EnumerateArray().Should().OnlyContain(h => predicate(h));
        var total = int.Parse(response.Headers.GetValues("X-Total-Count").Single());
        total.Should().Be(items.GetArrayLength());
    }

    private async Task<int> CompletedBroadSearchAsync()
    {
        var id = await StartBroadSearchAsync();
        _factory.Clock.Advance(TimeSpan.FromMilliseconds(500));
        return id;
    }

    private async Task<JsonElement> CompletedSearchAsync(string url)
    {
        var start = await _client.GetFromJsonAsync<JsonElement>(url);
        var id = start.GetProperty("searchId").GetInt32();
        _factory.Clock.Advance(TimeSpan.FromMilliseconds(500));
        return await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{id}?limit=1000");
    }

    private async Task<int> StartBroadSearchAsync() => await StartBroadSearchAsync(_client);

    private async Task<int> StartBroadSearchAsync(HttpClient client)
    {
        var response = await client.GetAsync(BroadSearchUrl(await TurkeyIdAsync(client), await MoscowIdAsync(client)));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("searchId").GetInt32();
    }

    private async Task<HttpResponseMessage> StartSearchRaw(DateOnly from, DateOnly to, int nightsFrom = 7, int nightsTo = 7, int adults = 2, string? childs = null)
    {
        var url = $"/search/api/v1/tours/search?departureId={await MoscowIdAsync()}&countryId={await TurkeyIdAsync()}&dateFrom={from:yyyy-MM-dd}&dateTo={to:yyyy-MM-dd}&nightsFrom={nightsFrom}&nightsTo={nightsTo}&adults={adults}&currency=RUB&onlyCharter=false";
        if (childs is not null)
            url += "&childs=" + childs;
        return await _client.GetAsync(url);
    }

    private string BroadSearchUrl(int countryId) => BroadSearchUrl(countryId, 1);

    private string BroadSearchUrl(int countryId, int departureId)
    {
        var from = Today().AddDays(14);
        var to = from.AddDays(6);
        return $"/search/api/v1/tours/search?departureId={departureId}&countryId={countryId}&dateFrom={from:yyyy-MM-dd}&dateTo={to:yyyy-MM-dd}&nightsFrom=7&nightsTo=7&adults=2&currency=RUB&onlyCharter=false";
    }

    private DateOnly Today() => DateOnly.FromDateTime(_factory.Clock.GetUtcNow().UtcDateTime);

    private async Task<int> MoscowIdAsync() => await MoscowIdAsync(_client);

    private static async Task<int> MoscowIdAsync(HttpClient client)
    {
        var items = await client.GetFromJsonAsync<JsonElement>("/search/api/v1/departures");
        return items.EnumerateArray().Single(x => x.GetProperty("name").GetString() == "Москва").GetProperty("id").GetInt32();
    }

    private async Task<int> TurkeyIdAsync() => await TurkeyIdAsync(_client);

    private static async Task<int> TurkeyIdAsync(HttpClient client)
    {
        var items = await client.GetFromJsonAsync<JsonElement>("/search/api/v1/countries");
        return items.EnumerateArray().Single(x => x.GetProperty("name").GetString() == "Турция").GetProperty("id").GetInt32();
    }

    private async Task<List<int>> AllHotelIdsAsync()
    {
        var ids = new List<int>();
        var countries = await _client.GetFromJsonAsync<JsonElement>("/search/api/v1/countries");
        foreach (var country in countries.EnumerateArray())
        {
            var response = await _client.GetAsync($"/search/api/v1/hotels?countryId={country.GetProperty("id").GetInt32()}&limit=1000");
            var items = await response.Content.ReadFromJsonAsync<JsonElement>();
            ids.AddRange(items.EnumerateArray().Select(x => x.GetProperty("id").GetInt32()));
        }

        return ids;
    }

    private async Task<List<string>> ReadTourIds(int searchId)
    {
        var results = await _client.GetFromJsonAsync<JsonElement>($"/search/api/v1/tours/search/{searchId}?limit=1000");
        return results.EnumerateArray().SelectMany(h => h.GetProperty("tours").EnumerateArray())
            .Select(t => t.GetProperty("id").GetString()!)
            .ToList();
    }

    private async Task<string> AnyTourIdAsync()
    {
        var searchId = await CompletedBroadSearchAsync();
        return (await ReadTourIds(searchId))[0];
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "TravelAgency.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Корень репозитория не найден.");
    }
}
