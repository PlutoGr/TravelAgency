using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.IntegrationTests.Search;

public sealed class SearchScenarioTests : IClassFixture<SearchScenarioApiFactory>
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly SearchScenarioApiFactory _factory;

    public SearchScenarioTests(SearchScenarioApiFactory factory) => _factory = factory;

    [Fact]
    public async Task IdenticalQuery_SecondVisitorJoinsSession_DoesNotSpendBudgetTwice()
    {
        await PrepareCatalogAsync();
        var query = await QueryAsync();
        using var first = Anonymous();
        using var second = Anonymous();

        var started = await first.PostAsJsonAsync("/supply/searches", query);
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var firstId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        await WaitCompletedAsync(first, firstId);

        var startsAfterFirst = _factory.Adapter.StartSearchCalls;
        var budgetAfterFirst = await VisitorsUsedAsync();
        startsAfterFirst.Should().Be(1);
        budgetAfterFirst.Should().BeGreaterThan(0);

        var joined = await second.PostAsJsonAsync("/supply/searches", query);
        joined.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondId = (await joined.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;

        secondId.Should().Be(firstId);
        _factory.Adapter.StartSearchCalls.Should().Be(startsAfterFirst);
        (await VisitorsUsedAsync()).Should().Be(budgetAfterFirst);
    }

    [Fact]
    public async Task Results_ComeByCursor_WithGrowingProgress_AndCutOffAfter30Seconds()
    {
        await PrepareCatalogAsync();
        _factory.Adapter.HangUntilTimeout = true;
        var query = await QueryAsync();
        using var client = Anonymous();

        var started = await client.PostAsJsonAsync("/supply/searches", query);
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;

        SearchPageDto? firstPage = null;
        for (var i = 0; i < 100; i++)
        {
            firstPage = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
            if (firstPage is { Progress: > 0 })
                break;
            await Task.Delay(20);
        }

        firstPage.Should().NotBeNull();
        firstPage!.Completed.Should().BeFalse();
        firstPage.Progress.Should().BeGreaterThan(0);
        var progressBefore = firstPage.Progress;

        _factory.Clock.Advance(TimeSpan.FromSeconds(30));

        SearchPageDto? last = null;
        for (var i = 0; i < 100; i++)
        {
            last = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
            if (last is { Completed: true })
                break;
            await Task.Delay(20);
        }

        last.Should().NotBeNull();
        last!.Completed.Should().BeTrue();
        last.Progress.Should().BeGreaterThanOrEqualTo(progressBefore);

        await PrepareCatalogAsync();
        var query2 = await QueryAsync();
        var started2 = await client.PostAsJsonAsync("/supply/searches", query2);
        var searchId2 = (await started2.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        SearchPageDto? firstPortion = null;
        for (var i = 0; i < 200; i++)
        {
            firstPortion = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId2}", Json);
            if (firstPortion is { Completed: true, Offers.Count: > 0 })
                break;
            await Task.Delay(20);
        }

        firstPortion.Should().NotBeNull();
        firstPortion!.Completed.Should().BeTrue();
        firstPortion.Offers.Should().NotBeEmpty();
        firstPortion.Cursor.Should().NotBeNullOrWhiteSpace();

        var next = await client.GetFromJsonAsync<SearchPageDto>(
            $"/supply/searches/{searchId2}?after={Uri.EscapeDataString(firstPortion.Cursor!)}", Json);
        next.Should().NotBeNull();
        next!.Progress.Should().BeGreaterThanOrEqualTo(firstPortion.Progress);
        next.Offers.Should().NotBeEmpty();
        next.Offers.Select(o => o.OfferId).Should().NotIntersectWith(firstPortion.Offers.Select(o => o.OfferId));
        (firstPortion.Offers.Count + next.Offers.Count).Should().BeGreaterThan(firstPortion.Offers.Count);
    }

    [Fact]
    public async Task ClientResponse_HidesSourceAndOperator_StaffResponseShowsThem()
    {
        await PrepareCatalogAsync();
        using var anonymous = Anonymous();
        var started = await anonymous.PostAsJsonAsync("/supply/searches", await QueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        var page = await WaitCompletedAsync(anonymous, searchId);
        page.Offers.Should().NotBeEmpty();

        var clientJson = await (await anonymous.GetAsync($"/supply/searches/{searchId}")).Content.ReadAsStringAsync();
        clientJson.Should().NotContain("source");
        clientJson.Should().NotContain("operator");
        clientJson.Should().NotContain("sourceOfferRef");
        clientJson.Should().NotContain("sourceTourUrl");
        clientJson.Should().NotContain("Оператор Альфа");
        clientJson.Should().NotContain("Оператор Бета");
        clientJson.Should().NotContain("operator.example");
        clientJson.Should().NotContain("ref-op");
        var folded = page.Offers.Where(o => o.Nights == 7).ToList();
        folded.Should().ContainSingle("клиентская выдача сворачивает одинаковые предложения разных операторов");
        folded[0].PriceRub.Should().Be(70_000);

        var offerId = folded[0].OfferId;
        (await anonymous.GetAsync($"/supply/staff/offers/{offerId}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var manager = Client(AppRoles.Manager);
        var staffResponse = await manager.GetAsync($"/supply/staff/offers/{offerId}");
        staffResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var staffJson = await staffResponse.Content.ReadAsStringAsync();
        staffJson.Should().Contain("source");
        staffJson.Should().Contain("operator");
        staffJson.Should().Contain("sourceOfferRef");
        staffJson.Should().Contain("sourceTourUrl");
        var staff = JsonSerializer.Deserialize<StaffOfferDto>(staffJson, Json);
        staff.Should().NotBeNull();
        staff!.Source.Should().NotBeNull();
        staff.Operator.Should().NotBeNull();
        staff.SourceOfferRef.Should().NotBeNullOrWhiteSpace();
        staff.SourceTourUrl.Should().NotBeNullOrWhiteSpace();
        staff.Variants.Should().HaveCountGreaterThan(1);
    }

    [Fact]
    public async Task Actualize_WithoutLogin_Is401_RepeatWithin10Minutes_DoesNotSpendBudget()
    {
        await PrepareCatalogAsync();
        using var anonymous = Anonymous();
        var started = await anonymous.PostAsJsonAsync("/supply/searches", await QueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        var page = await WaitCompletedAsync(anonymous, searchId);
        var offerId = page.Offers[0].OfferId;

        (await anonymous.PostAsync($"/supply/offers/{offerId}/actualize", null))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var client = Client(AppRoles.Client);
        var first = await client.PostAsync($"/supply/offers/{offerId}/actualize", null);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstBody = await first.Content.ReadFromJsonAsync<ActualizeDto>(Json);
        firstBody.Should().NotBeNull();
        firstBody!.PriceRub.Should().BeGreaterThan(0);
        var actualizeCalls = _factory.Adapter.ActualizeCalls;
        var budget = await ActualizationUsedAsync();
        actualizeCalls.Should().Be(1);
        budget.Should().BeGreaterThan(0);

        var second = await client.PostAsync($"/supply/offers/{offerId}/actualize", null);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        _factory.Adapter.ActualizeCalls.Should().Be(actualizeCalls);
        (await ActualizationUsedAsync()).Should().Be(budget);

        var clientJson = await second.Content.ReadAsStringAsync();
        clientJson.Should().NotContain("source");
        clientJson.Should().NotContain("operator");
        clientJson.Should().NotContain("sourceOfferRef");
        clientJson.Should().NotContain("operator.example");
    }

    [Fact]
    public async Task Session_ExpiresAfter15Minutes()
    {
        await PrepareCatalogAsync();
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await QueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        await WaitCompletedAsync(client, searchId);

        (await client.GetAsync($"/supply/searches/{searchId}")).StatusCode.Should().Be(HttpStatusCode.OK);

        _factory.Clock.Advance(TimeSpan.FromMinutes(15));
        (await client.GetAsync($"/supply/searches/{searchId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var restarted = await client.PostAsJsonAsync("/supply/searches", await QueryAsync());
        restarted.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var newId = (await restarted.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        newId.Should().NotBe(searchId);
    }

    [Fact]
    public async Task OrphanedRunningSession_IsResumed_WhenSameQueryIsPostedAgain()
    {
        await PrepareCatalogAsync();
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await QueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        await WaitCompletedAsync(client, searchId);
        var startsAfterFirst = _factory.Adapter.StartSearchCalls;

        // Дождаться полного завершения предыдущего поиска перед имитацией перезапуска.
        var service = _factory.Services.GetRequiredService<TravelAgency.Supplier.Infrastructure.Search.SearchService>();
        var active = (System.Collections.Concurrent.ConcurrentDictionary<Guid, byte>)typeof(TravelAgency.Supplier.Infrastructure.Search.SearchService)
            .GetField("_active", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(service)!;
        for (var i = 0; i < 200 && active.ContainsKey(searchId); i++)
            await Task.Delay(20);
        active.ContainsKey(searchId).Should().BeFalse();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var session = await db.SearchSessions.SingleAsync(s => s.Id == searchId);
            session.Status = "running";
            session.Progress = 10;
            await db.SearchOffers.Where(o => o.SessionId == searchId).ExecuteDeleteAsync();
            await db.SaveChangesAsync();
        }

        // После перезапуска процесса кэш в памяти пуст.
        _factory.Services.GetRequiredService<TravelAgency.Supplier.Infrastructure.Search.HotSessionCache>().Remove(searchId);

        var resumed = await client.PostAsJsonAsync("/supply/searches", await QueryAsync());
        resumed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await resumed.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId.Should().Be(searchId);

        var page = await WaitCompletedAsync(client, searchId);
        page.Completed.Should().BeTrue();
        page.Offers.Should().NotBeEmpty();
        _factory.Adapter.StartSearchCalls.Should().BeGreaterThan(startsAfterFirst);
    }

    [Fact]
    public async Task SearchTables_AreUnlogged()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var persistence = await db.Database
            .SqlQueryRaw<string>("""
                SELECT relpersistence::text AS "Value"
                FROM pg_class
                WHERE relname IN ('search_sessions', 'search_offers')
                """)
            .ToListAsync();
        persistence.Should().HaveCount(2);
        persistence.Should().OnlyContain(v => v == "u");
    }

    [Fact]
    public async Task Search_RejectsDatesNightsAdultsAndChildrenOutsideLimits()
    {
        await PrepareCatalogAsync();
        using var client = Anonymous();
        var ids = await CatalogIdsAsync();
        var today = _factory.Today;

        var tooFar = await client.PostAsJsonAsync("/supply/searches", Query(ids, today.AddDays(366), today.AddDays(367), 7, 7, 2, []));
        tooFar.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var nights = await client.PostAsJsonAsync("/supply/searches", Query(ids, today.AddDays(14), today.AddDays(16), 0, 7, 2, []));
        nights.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var adults = await client.PostAsJsonAsync("/supply/searches", Query(ids, today.AddDays(14), today.AddDays(16), 7, 7, 7, []));
        adults.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var children = await client.PostAsJsonAsync("/supply/searches", Query(ids, today.AddDays(14), today.AddDays(16), 7, 7, 2, [1, 2, 3, 4]));
        children.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Cursor_ReturnsLaterCheaperOffers_WhenPreviousCursorOfferWasReplaced()
    {
        await PrepareCatalogAsync();
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await QueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        var all = await WaitCompletedAsync(client, searchId);
        all.Offers.Should().NotBeEmpty();

        var replacedId = Guid.NewGuid();
        var cheaperId = Guid.NewGuid();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var cursorOffer = await db.SearchOffers.SingleAsync(o => o.OfferId == all.CursorId());
            var original = JsonSerializer.Deserialize<OfferPublicDto>(cursorOffer.PublicJson, Json)!;

            cursorOffer.PriceRub = original.PriceRub;
            AddReplacement(db, cursorOffer, original, replacedId, cursorOffer.FoldKey,
                original.PriceRub - 1, cursorOffer.ReceivedAt.AddSeconds(1), cursorOffer.ArrivalSeq + 1);
            AddReplacement(db, cursorOffer, original, cheaperId, "another-fold-key",
                1, cursorOffer.ReceivedAt.AddSeconds(2), cursorOffer.ArrivalSeq + 2);
            db.SearchOffers.Remove(cursorOffer);
            await db.SaveChangesAsync();
        }

        var next = await client.GetFromJsonAsync<SearchPageDto>(
            $"/supply/searches/{searchId}?after={Uri.EscapeDataString(all.Cursor!)}", Json);
        next.Should().NotBeNull();
        next!.Offers.Select(o => o.OfferId).Should().Equal(replacedId, cheaperId);

        using var invalid = await client.GetAsync($"/supply/searches/{searchId}?after=invalid");
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static void AddReplacement(
        SupplierDbContext db,
        TravelAgency.Supplier.Domain.Entities.SearchOffer source,
        OfferPublicDto original,
        Guid id,
        string foldKey,
        decimal price,
        DateTimeOffset receivedAt,
        long arrivalSeq)
    {
        db.SearchOffers.Add(new TravelAgency.Supplier.Domain.Entities.SearchOffer
        {
            OfferId = id,
            SessionId = source.SessionId,
            MergeKey = id.ToString("N"),
            FoldKey = foldKey,
            HotelId = source.HotelId,
            SourceId = source.SourceId,
            OperatorId = source.OperatorId,
            PriceRub = price,
            PublicJson = JsonSerializer.Serialize(original with { OfferId = id, PriceRub = price }, Json),
            StaffJson = source.StaffJson,
            ReceivedAt = receivedAt,
            ArrivalSeq = arrivalSeq
        });
    }

    private async Task PrepareCatalogAsync()
    {
        await _factory.ResetAsync();
        await LoadDictionariesAndHotelsAsync();
    }

    private async Task<SearchQueryDto> QueryAsync()
    {
        var ids = await CatalogIdsAsync();
        var today = _factory.Today;
        return Query(ids, today.AddDays(14), today.AddDays(16), 7, 8, 2, []);
    }

    private static SearchQueryDto Query(
        CatalogIds ids, DateOnly from, DateOnly to, int nightsFrom, int nightsTo, int adults, int[] children)
        => new(ids.CityId, ids.CountryId, [], [], from, to, nightsFrom, nightsTo, adults, children, [], null);

    private async Task<CatalogIds> CatalogIdsAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var country = await db.Countries.SingleAsync(c => c.Name == "Турция");
        var city = await db.DepartureCities.SingleAsync(c => c.Name == "Москва");
        return new CatalogIds(country.Id, city.Id);
    }

    private async Task LoadDictionariesAndHotelsAsync()
    {
        await RunJobAsync(JobKinds.Dictionaries);
        await RunJobAsync(JobKinds.Hotels);
    }

    private async Task RunJobAsync(string jobKind)
    {
        using var admin = Client(AppRoles.Admin);
        var started = await admin.PostAsJsonAsync($"/supply/admin/sources/{_factory.SourceId}/runs", new StartRunRequest(jobKind));
        started.StatusCode.Should().Be(HttpStatusCode.OK);
        var run = await started.Content.ReadFromJsonAsync<StartRunResponse>();
        run.Should().NotBeNull();

        SourceRunDto? finished = null;
        for (var i = 0; i < 240; i++)
        {
            var journal = await admin.GetFromJsonAsync<SourceRunListDto>($"/supply/admin/runs?sourceId={_factory.SourceId}&pageSize=50");
            finished = journal?.Items.FirstOrDefault(r => r.Id == run!.RunId && r.Status != "running");
            if (finished is not null)
                break;
            await Task.Delay(50);
        }

        finished.Should().NotBeNull();
        finished!.Status.Should().Be("succeeded", finished.ErrorMessage);
    }

    private async Task<SearchPageDto> WaitCompletedAsync(HttpClient client, Guid searchId)
    {
        SearchPageDto? page = null;
        for (var i = 0; i < 200; i++)
        {
            var response = await client.GetAsync($"/supply/searches/{searchId}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            page = await response.Content.ReadFromJsonAsync<SearchPageDto>(Json);
            if (page is { Completed: true })
                break;
            await Task.Delay(20);
        }

        page.Should().NotBeNull();
        page!.Completed.Should().BeTrue();
        var offers = new List<OfferPublicDto>(page.Offers);
        var cursor = page.Cursor;
        while (!string.IsNullOrWhiteSpace(cursor))
        {
            var next = await client.GetFromJsonAsync<SearchPageDto>(
                $"/supply/searches/{searchId}?after={Uri.EscapeDataString(cursor)}", Json);
            next.Should().NotBeNull();
            if (next!.Offers.Count == 0)
                break;
            offers.AddRange(next.Offers);
            if (string.Equals(next.Cursor, cursor, StringComparison.Ordinal))
                break;
            cursor = next.Cursor;
        }

        return page with { Offers = offers, Cursor = cursor };
    }

    private async Task<int> VisitorsUsedAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.SourceBudgetDays
            .Where(b => b.SourceId == _factory.SourceId && b.Share == BudgetShareNames.Visitors)
            .Select(b => b.Used)
            .FirstOrDefaultAsync();
    }

    private async Task<int> ActualizationUsedAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.SourceBudgetDays
            .Where(b => b.SourceId == _factory.SourceId && b.Share == BudgetShareNames.Actualization)
            .Select(b => b.Used)
            .FirstOrDefaultAsync();
    }

    private HttpClient Anonymous() => _factory.CreateClient();

    private HttpClient Client(string role)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(Guid.NewGuid(), role));
        return client;
    }

    private sealed record CatalogIds(Guid CountryId, Guid CityId);

    private sealed record SearchQueryDto(
        Guid DepartureCityId,
        Guid CountryId,
        Guid[] ResortIds,
        Guid[] HotelIds,
        DateOnly DateFrom,
        DateOnly DateTo,
        int NightsFrom,
        int NightsTo,
        int Adults,
        int[] ChildAges,
        Guid[] Meals,
        int? StarsFrom);

    private sealed record SearchStartedDto(Guid SearchId);

    private sealed record SearchPageDto(int Progress, bool Completed, List<OfferPublicDto> Offers, string? Cursor)
    {
        public Guid CursorId() => Guid.Parse(Cursor!.Split('_')[1]);
    }

    private sealed record OfferPublicDto(
        Guid OfferId,
        Guid HotelId,
        string HotelName,
        DateOnly DepartureDate,
        int Nights,
        string RoomName,
        string Meal,
        bool FlightIncluded,
        decimal PriceRub,
        string Availability,
        bool InstantConfirm);

    private sealed record StaffOfferDto(
        Guid OfferId,
        Guid HotelId,
        string HotelName,
        DateOnly DepartureDate,
        int Nights,
        string RoomName,
        string Meal,
        bool FlightIncluded,
        decimal PriceRub,
        string Availability,
        bool InstantConfirm,
        NamedCodeDto Source,
        NamedCodeDto Operator,
        string SourceOfferRef,
        string? SourceTourUrl,
        List<StaffVariantDto> Variants);

    private sealed record NamedCodeDto(string Code, string Name);

    private sealed record StaffVariantDto(Guid OfferId, decimal PriceRub, NamedCodeDto Source, NamedCodeDto Operator);

    private sealed record ActualizeDto(string Status, decimal? PriceRub, List<FlightDto> Flights, List<SurchargeDto> Surcharges, string Availability);

    private sealed record FlightDto(string Direction, string Carrier, string FlightNumber, string FromAirport, string ToAirport);

    private sealed record SurchargeDto(string Name, decimal Amount, string Currency);
}
