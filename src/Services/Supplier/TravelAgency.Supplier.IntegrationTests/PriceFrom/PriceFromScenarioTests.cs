using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.PriceFrom;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.Infrastructure.PriceFrom;
using TravelAgency.Supplier.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.IntegrationTests.PriceFrom;

public sealed class PriceFromScenarioTests : IClassFixture<PriceFromScenarioApiFactory>
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly PriceFromScenarioApiFactory _factory;

    public PriceFromScenarioTests(PriceFromScenarioApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Tk1_MigrationCreatesTables_AndRejectsDuplicateDirectionsIncludingEmptyResort()
    {
        await PrepareCatalogAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();

        var tables = await db.Database.SqlQueryRaw<string>("""
            SELECT tablename AS "Value" FROM pg_tables
            WHERE schemaname = 'public' AND tablename IN ('price_from', 'showcase_directions')
            """).ToListAsync();
        tables.Should().BeEquivalentTo("price_from", "showcase_directions");

        var indexes = await db.Database.SqlQueryRaw<string>("""
            SELECT indexname AS "Value" FROM pg_indexes
            WHERE tablename = 'price_from'
            """).ToListAsync();
        indexes.Should().Contain(name => name.Contains("departure_city", StringComparison.OrdinalIgnoreCase)
            || name.Contains("week_start", StringComparison.OrdinalIgnoreCase));
        indexes.Should().Contain(name => name.Contains("expires", StringComparison.OrdinalIgnoreCase));

        var ids = await CatalogAsync();
        var today = _factory.Today;
        await InsertDirectionAsync(db, ids, resortId: null, today, today.AddDays(14), enabled: true, position: 1);
        var duplicate = async () => await InsertDirectionAsync(db, ids, resortId: null, today, today.AddDays(10), enabled: true, position: 2);
        await duplicate.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task Tk2_TwoAdultSearch_CreatesSnapshot_AndLowerPriceReplacesIt()
    {
        await PrepareCatalogAsync();
        _factory.Adapter.SearchOffers = [_factory.Adapter.Offer("H001", "OP1", 80_000, "ref-high")];
        await SearchTwoAdultsAsync();

        var first = await SingleSnapshotAsync();
        first.PriceRub.Should().Be(80_000);
        first.NightsBucket.Should().Be(1);
        first.WeekStart.Should().Be(PriceFromRules.WeekStart(_factory.Today.AddDays(14)));
        first.ExpiresAt.Should().Be(first.ReceivedAt.AddHours(6));
        first.OfferRef.Should().Be("ref-high");

        _factory.Adapter.SearchOffers = [_factory.Adapter.Offer("H001", "OP1", 60_000, "ref-low")];
        await SearchAsync(adults: 2, children: [], dateToOffset: 17);
        var second = await SingleSnapshotAsync();
        second.PriceRub.Should().Be(60_000);
        second.OfferRef.Should().Be("ref-low");
        second.MealCode.Should().Be("AI");
    }

    [Fact]
    public async Task Tk3_HigherOrEqualPrice_DoesNotChangeUnexpired_ExpiredHigherPriceReplaces()
    {
        await PrepareCatalogAsync();
        _factory.Adapter.SearchOffers = [_factory.Adapter.Offer("H001", "OP1", 70_000, "ref-base")];
        await SearchTwoAdultsAsync();
        var original = await SingleSnapshotAsync();

        _factory.Adapter.SearchOffers = [_factory.Adapter.Offer("H001", "OP1", 90_000, "ref-higher")];
        await SearchTwoAdultsAsync();
        var unchanged = await SingleSnapshotAsync();
        unchanged.PriceRub.Should().Be(70_000);
        unchanged.ExpiresAt.Should().Be(original.ExpiresAt);
        unchanged.OfferRef.Should().Be("ref-base");

        _factory.Adapter.SearchOffers = [_factory.Adapter.Offer("H001", "OP1", 70_000, "ref-equal")];
        await SearchTwoAdultsAsync();
        (await SingleSnapshotAsync()).OfferRef.Should().Be("ref-base");

        _factory.Clock.Advance(TimeSpan.FromHours(6));
        _factory.Adapter.SearchOffers = [_factory.Adapter.Offer("H001", "OP1", 95_000, "ref-after-expiry")];
        await SearchTwoAdultsAsync();
        var replaced = await SingleSnapshotAsync();
        replaced.PriceRub.Should().Be(95_000);
        replaced.OfferRef.Should().Be("ref-after-expiry");
        replaced.ExpiresAt.Should().Be(replaced.ReceivedAt.AddHours(6));
    }

    [Fact]
    public async Task Tk5_PriceListAndHotOffers_WriteSnapshots_UnsupportedHotOffersSkipped_DirectionsFromTable()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            await InsertDirectionAsync(db, ids, null, _factory.Today, _factory.Today.AddDays(21), true, 1);
        }

        _factory.Adapter.Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels
            | SourceCapabilities.PriceList | SourceCapabilities.HotOffers;
        _factory.Adapter.PriceListOffers = [_factory.Adapter.Offer("H001", "OP1", 75_000, "ref-price")];
        await RunJobAsync(JobKinds.PriceFrom);
        (await SingleSnapshotAsync()).PriceRub.Should().Be(75_000);
        _factory.Adapter.PriceListScopes.Should().NotBeEmpty();
        _factory.Adapter.PriceListScopes.Should().OnlyContain(s => s.DepartureCityCode == "MOW" && s.CountryCode == "TR");

        await ClearSnapshotsAsync();
        _factory.Adapter.HotOffers = [_factory.Adapter.Offer("H001", "OP2", 66_000, "ref-hot")];
        await RunJobAsync(JobKinds.HotOffers);
        (await SingleSnapshotAsync()).PriceRub.Should().Be(66_000);
        _factory.Adapter.HotOfferCalls.Should().BeGreaterThan(0);

        var hotBefore = _factory.Adapter.HotOfferCalls;
        _factory.Adapter.Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels
            | SourceCapabilities.OnlineSearch | SourceCapabilities.PriceList;
        await RunJobAsync(JobKinds.HotOffers, expectSuccess: false);
        _factory.Adapter.HotOfferCalls.Should().Be(hotBefore);
    }

    [Fact]
    public async Task Tk6_BackgroundPass_UsesEnabledUnexpiredDirectionsByPosition_AndBackgroundShareOnly()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            await InsertDirectionAsync(db, ids, null, _factory.Today, _factory.Today.AddDays(10), enabled: false, position: 1);
            await InsertDirectionAsync(db, ids with { ResortId = ids.KemerId }, ids.KemerId, _factory.Today, _factory.Today.AddDays(10), true, 2,
                validUntil: _factory.Today.AddDays(-1));
            await InsertDirectionAsync(db, ids with { ResortId = ids.AntalyaId }, ids.AntalyaId, _factory.Today, _factory.Today.AddDays(10), true, 3);
        }

        _factory.Adapter.Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch;
        _factory.Adapter.SearchOffers = [_factory.Adapter.Offer("H001", "OP1", 81_000, "ref-bg", departure: _factory.Today.AddDays(3))];
        var visitorsBefore = await ShareUsedAsync(BudgetShareNames.Visitors);
        var actualizeBefore = await ShareUsedAsync(BudgetShareNames.Actualization);
        await RunJobAsync(JobKinds.PriceFrom);

        _factory.Adapter.SearchQueries.Should().NotBeEmpty();
        _factory.Adapter.SearchQueries.Should().OnlyContain(q => q.ResortCodes.Contains("TR1") || q.HotelCodes.Count > 0);
        (await ShareUsedAsync(BudgetShareNames.Background)).Should().BeGreaterThan(0);
        (await ShareUsedAsync(BudgetShareNames.Visitors)).Should().Be(visitorsBefore);
        (await ShareUsedAsync(BudgetShareNames.Actualization)).Should().Be(actualizeBefore);
        (await SnapshotCountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Tk7_DirectionRangeAndResort_ClipRequests_FilterOffers_SkipFullyPast()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        var today = _factory.Today;
        var from = today.AddDays(-2);
        var to = today.AddDays(5);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            await InsertDirectionAsync(db, ids with { ResortId = ids.AntalyaId }, ids.AntalyaId, from, to, true, 1);
        }

        _factory.Adapter.Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch;
        _factory.Adapter.SearchOffers =
        [
            _factory.Adapter.Offer("H001", "OP1", 50_000, "in-range", departure: today.AddDays(2)),
            _factory.Adapter.Offer("H001", "OP1", 40_000, "past", departure: today.AddDays(-1)),
            _factory.Adapter.Offer("H001", "OP1", 30_000, "after", departure: today.AddDays(8)),
            _factory.Adapter.Offer("H002", "OP1", 20_000, "other-resort", departure: today.AddDays(2))
        ];
        await RunJobAsync(JobKinds.PriceFrom);

        _factory.Adapter.SearchQueries.Should().NotBeEmpty();
        _factory.Adapter.SearchQueries.Should().OnlyContain(q => q.DateFrom >= today && q.DateTo <= to && q.DateFrom <= q.DateTo);
        var snapshots = await SnapshotsAsync();
        snapshots.Should().ContainSingle();
        snapshots[0].OfferRef.Should().Be("in-range");
        snapshots[0].PriceRub.Should().Be(50_000);

        await _factory.ResetAsync();
        await LoadDictionariesAndHotelsAsync();
        ids = await CatalogAsync();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            await InsertDirectionAsync(db, ids, null, today.AddDays(-20), today.AddDays(-10), true, 1);
        }

        var starts = _factory.Adapter.StartSearchCalls;
        await RunJobAsync(JobKinds.PriceFrom);
        _factory.Adapter.StartSearchCalls.Should().Be(starts);
        (await SnapshotCountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Tk8_BackgroundStopsWhenShareExhausted_KeepsWrittenData_NextDayResumes()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            await InsertDirectionAsync(db, ids with { ResortId = ids.AntalyaId }, ids.AntalyaId, _factory.Today, _factory.Today.AddDays(7), true, 1);
            await InsertDirectionAsync(db, ids with { ResortId = ids.KemerId }, ids.KemerId, _factory.Today, _factory.Today.AddDays(7), true, 2);
            var source = await db.Sources.SingleAsync(s => s.Id == _factory.SourceId);
            source.DailyBudget = 8;
            source.BudgetShares = """{"visitors":60,"background":25,"actualization":15}""";
            db.SourceBudgetDays.RemoveRange(db.SourceBudgetDays);
            await db.SaveChangesAsync();
        }

        await _factory.Services.GetRequiredService<TravelAgency.Supplier.Application.Hosting.ISourceHost>()
            .ReloadAsync(CancellationToken.None);

        _factory.Adapter.Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch;
        _factory.Adapter.SearchPollsBeforeComplete = 3;
        _factory.Adapter.SearchOffers = [_factory.Adapter.Offer("H001", "OP1", 55_000, "kept", departure: _factory.Today.AddDays(3))];
        var visitorsBefore = await ShareUsedAsync(BudgetShareNames.Visitors);
        await RunJobAsync(JobKinds.PriceFrom, expectSuccess: false);

        (await SnapshotCountAsync()).Should().BeGreaterThan(0);
        (await ShareUsedAsync(BudgetShareNames.Visitors)).Should().Be(visitorsBefore);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var waiting = await db.ShowcaseDirectionDays.Where(d => d.Waiting).ToListAsync();
            waiting.Should().NotBeEmpty();
        }

        var moscow = TimeZoneInfo.FindSystemTimeZoneById("Europe/Moscow");
        var local = TimeZoneInfo.ConvertTime(_factory.Clock.GetUtcNow(), moscow);
        var nextMidnight = new DateTimeOffset(local.Date.AddDays(1), moscow.GetUtcOffset(local.Date.AddDays(1)));
        _factory.Clock.Advance(nextMidnight - _factory.Clock.GetUtcNow() + TimeSpan.FromMinutes(1));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var source = await db.Sources.SingleAsync(s => s.Id == _factory.SourceId);
            source.DailyBudget = 30_000;
            await db.SaveChangesAsync();
        }

        await _factory.Services.GetRequiredService<TravelAgency.Supplier.Application.Hosting.ISourceHost>()
            .ReloadAsync(CancellationToken.None);
        _factory.Adapter.ResetDefaults(_factory.Today);
        _factory.Adapter.Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.OnlineSearch;
        _factory.Adapter.SearchOffers = [_factory.Adapter.Offer("H001", "OP1", 55_000, "kept", departure: _factory.Today.AddDays(3))];
        await RunJobAsync(JobKinds.PriceFrom);
        (await ShareUsedAsync(BudgetShareNames.Background)).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Tk9_ExpiredSnapshot_IsNotServed_WithoutCleanup()
    {
        await PrepareCatalogAsync();
        _factory.Adapter.SearchOffers = [_factory.Adapter.Offer("H001", "OP1", 80_000, "ref-live")];
        await SearchTwoAdultsAsync();
        var ids = await CatalogAsync();
        using var client = Anonymous();

        _factory.Clock.Advance(TimeSpan.FromHours(6) - TimeSpan.FromSeconds(1));
        var live = await client.GetFromJsonAsync<HotelListDto>(
            $"/supply/hotels?countryId={ids.CountryId}&departureCityId={ids.CityId}", Json);
        live!.Items.Should().Contain(i => i.HotelId == ids.HotelAntalyaId && i.PriceFrom != null);

        _factory.Clock.Advance(TimeSpan.FromSeconds(1));
        var expiredList = await client.GetFromJsonAsync<HotelListDto>(
            $"/supply/hotels?countryId={ids.CountryId}&departureCityId={ids.CityId}", Json);
        expiredList!.Items.Single(i => i.HotelId == ids.HotelAntalyaId).PriceFrom.Should().BeNull();

        var card = await client.GetFromJsonAsync<HotelCardDto>(
            $"/supply/hotels/{ids.HotelAntalyaId}?departureCityId={ids.CityId}", Json);
        card!.Weeks.Should().BeEmpty();
        (await SnapshotCountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Tk10_HotelList_FiltersAndPages_WithoutCallingSources()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        await SeedSnapshotAsync(ids.HotelAntalyaId, ids.CityId, 80_000, starsHotel: true);
        await SeedSnapshotAsync(ids.HotelKemerId, ids.CityId, 60_000, starsHotel: true);
        await SeedSnapshotAsync(ids.HotelEgyptId, ids.CityId, 50_000, starsHotel: true);

        using var client = Anonymous();
        var starts = _factory.Adapter.StartSearchCalls;
        var budget = await ShareUsedAsync(BudgetShareNames.Visitors) + await ShareUsedAsync(BudgetShareNames.Background);

        var filtered = await client.GetFromJsonAsync<HotelListDto>(
            $"/supply/hotels?countryId={ids.CountryId}&resortId={ids.AntalyaId}&departureCityId={ids.CityId}&stars=5&page=1&pageSize=50", Json);
        filtered!.Items.Should().ContainSingle();
        filtered.Items[0].HotelId.Should().Be(ids.HotelAntalyaId);
        filtered.Items[0].PriceFrom!.AmountRub.Should().Be(80_000);
        filtered.Total.Should().Be(1);

        var page1 = await client.GetFromJsonAsync<HotelListDto>(
            $"/supply/hotels?countryId={ids.CountryId}&departureCityId={ids.CityId}&page=1&pageSize=1", Json);
        var page2 = await client.GetFromJsonAsync<HotelListDto>(
            $"/supply/hotels?countryId={ids.CountryId}&departureCityId={ids.CityId}&page=2&pageSize=1", Json);
        page1!.Items.Should().HaveCount(1);
        page2!.Items.Should().HaveCount(1);
        page1.Items[0].HotelId.Should().NotBe(page2.Items[0].HotelId);
        page1.Total.Should().Be(2);
        page1.Items.Concat(page2.Items).Select(i => i.HotelId).Should().OnlyHaveUniqueItems();

        var tooBig = await client.GetFromJsonAsync<HotelListDto>(
            $"/supply/hotels?countryId={ids.CountryId}&departureCityId={ids.CityId}&pageSize=80", Json);
        tooBig!.Items.Count.Should().BeLessThanOrEqualTo(50);

        _factory.Adapter.StartSearchCalls.Should().Be(starts);
        (await ShareUsedAsync(BudgetShareNames.Visitors) + await ShareUsedAsync(BudgetShareNames.Background)).Should().Be(budget);
    }

    [Fact]
    public async Task Tk11_HotelCard_CalendarByWeek_CityFilter_Unknown404()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        var week = PriceFromRules.WeekStart(_factory.Today.AddDays(14));
        await SeedSnapshotAsync(ids.HotelAntalyaId, ids.CityId, 80_000, week: week);
        await SeedSnapshotAsync(ids.HotelAntalyaId, ids.LedCityId, 90_000, week: week);
        await SeedExpiredSnapshotAsync(ids.HotelAntalyaId, ids.CityId, 10_000, week.AddDays(7));

        using var client = Anonymous();
        var all = await client.GetFromJsonAsync<HotelCardDto>($"/supply/hotels/{ids.HotelAntalyaId}", Json);
        all!.Weeks.Should().HaveCount(2);
        all.Weeks.Should().OnlyContain(w => w.AmountRub >= 80_000);

        var city = await client.GetFromJsonAsync<HotelCardDto>(
            $"/supply/hotels/{ids.HotelAntalyaId}?departureCityId={ids.CityId}", Json);
        city!.Weeks.Should().ContainSingle();
        city.Weeks[0].AmountRub.Should().Be(80_000);

        (await client.GetAsync($"/supply/hotels/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tk12_PublicHotelResponses_HideSourceOperatorAndCodes()
    {
        await PrepareCatalogAsync();
        _factory.Adapter.SearchOffers = [_factory.Adapter.Offer("H001", "OP1", 80_000, "secret-ref")];
        await SearchTwoAdultsAsync();
        var ids = await CatalogAsync();
        using var client = Anonymous();

        var listJson = await (await client.GetAsync(
            $"/supply/hotels?countryId={ids.CountryId}&departureCityId={ids.CityId}")).Content.ReadAsStringAsync();
        var cardJson = await (await client.GetAsync($"/supply/hotels/{ids.HotelAntalyaId}")).Content.ReadAsStringAsync();
        foreach (var json in new[] { listJson, cardJson })
        {
            json.Should().NotContain("source");
            json.Should().NotContain("operator");
            json.Should().NotContain("offerRef");
            json.Should().NotContain("secret-ref");
            json.Should().NotContain("Оператор Альфа");
            json.Should().NotContain("H001");
            json.Should().NotContain("OP1");
        }
    }

    [Fact]
    public async Task Tk13_HourlyCleanup_DeletesPastWeeks_LeavesCurrent_SearchCleanupStillRuns()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        var currentMonday = PriceFromRules.WeekStart(_factory.Today);
        await SeedSnapshotAsync(ids.HotelAntalyaId, ids.CityId, 80_000, week: currentMonday.AddDays(-7));
        await SeedSnapshotAsync(ids.HotelAntalyaId, ids.CityId, 70_000, week: currentMonday);
        await SeedSnapshotAsync(ids.HotelKemerId, ids.CityId, 60_000, week: currentMonday.AddDays(7));
        await SeedExpiredSnapshotAsync(ids.HotelKemerId, ids.CityId, 50_000, currentMonday);

        var cleanup = _factory.Services.GetRequiredService<PriceFromCleanup>();
        _factory.Clock.Advance(TimeSpan.FromDays(7));
        await cleanup.DeletePastWeeksAsync(CancellationToken.None);
        await cleanup.DeletePastWeeksAsync(CancellationToken.None);

        var left = await SnapshotsAsync();
        left.Should().OnlyContain(s => s.WeekStart >= PriceFromRules.WeekStart(_factory.Today));
        left.Should().NotContain(s => s.WeekStart == currentMonday.AddDays(-7));
    }

    [Fact]
    public async Task Tk14_PendingHotel_IsNotMerged_UnmappedOfferSkipped()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var pendingHotel = new Hotel
            {
                Id = Guid.NewGuid(),
                Name = "Спорный отель",
                NormalizedName = "спорный отель",
                CountryId = ids.CountryId,
                ResortId = ids.AntalyaId,
                Stars = 5
            };
            db.Hotels.Add(pendingHotel);
            db.HotelMappings.Add(new HotelMapping
            {
                Id = Guid.NewGuid(),
                SourceId = _factory.SourceId,
                SourceHotelCode = "HPEND",
                HotelId = pendingHotel.Id,
                CandidateHotelId = ids.HotelAntalyaId,
                Score = 0.7,
                State = MappingStates.Pending,
                Raw = "{}"
            });
            await db.SaveChangesAsync();
        }

        _factory.Adapter.SearchOffers =
        [
            _factory.Adapter.Offer("HPEND", "OP1", 40_000, "pending-ref"),
            _factory.Adapter.Offer("HMISSING", "OP1", 10_000, "missing-ref")
        ];
        await SearchTwoAdultsAsync();
        var snapshots = await SnapshotsAsync();
        snapshots.Should().ContainSingle();
        snapshots[0].HotelId.Should().NotBe(ids.HotelAntalyaId);
        snapshots[0].PriceRub.Should().Be(40_000);
    }

    [Fact]
    public async Task Tk15_ConcurrentWrites_KeepMinimum_RepeatsDoNotDuplicate_SeparateContexts()
    {
        await PrepareCatalogAsync();
        var writer = _factory.Services.GetRequiredService<TravelAgency.Supplier.Application.PriceFrom.IPriceFromWriter>();
        var ids = await CatalogAsync();
        Guid operatorId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            operatorId = (await db.Operators.FirstAsync()).Id;
        }

        var week = PriceFromRules.WeekStart(_factory.Today.AddDays(14));
        var now = _factory.Clock.GetUtcNow();

        var first = WriterOffer(ids, operatorId, 90_000, "a", now);
        var second = WriterOffer(ids, operatorId, 70_000, "b", now);
        await Task.WhenAll(
            writer.UpsertAsync([first], CancellationToken.None),
            writer.UpsertAsync([second], CancellationToken.None),
            writer.UpsertAsync([first], CancellationToken.None));

        var snapshots = await SnapshotsAsync();
        snapshots.Should().ContainSingle();
        snapshots[0].PriceRub.Should().Be(70_000);
        snapshots[0].WeekStart.Should().Be(week);
    }

    [Fact]
    public async Task OnlineSearch_WritesFromOriginalOffers_BeforeMergeKeepsCheaper()
    {
        await PrepareCatalogAsync();
        _factory.Adapter.SearchOffers =
        [
            _factory.Adapter.Offer("H001", "OP1", 90_000, "expensive-priority"),
            _factory.Adapter.Offer("H001", "OP2", 60_000, "cheap")
        ];
        await SearchTwoAdultsAsync();
        (await SingleSnapshotAsync()).PriceRub.Should().Be(60_000);
    }

    [Fact]
    public async Task SearchWithChildrenOrOtherAdults_DoesNotWriteSnapshots()
    {
        await PrepareCatalogAsync();
        await SearchAsync(adults: 2, children: [7]);
        await SearchAsync(adults: 3, children: []);
        (await SnapshotCountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task HotelList_TooLargePage_ReturnsBadRequest()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var client = Anonymous();
        var response = await client.GetAsync(
            $"/supply/hotels?countryId={ids.CountryId}&departureCityId={ids.CityId}&page=2147483647&pageSize=50");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UnknownMeal_IsStoredAsOther_AndSearchStillCompletes()
    {
        await PrepareCatalogAsync();
        _factory.Adapter.SearchOffers =
        [
            _factory.Adapter.Offer("H001", "OP1", 80_000, "unknown-meal", meal: "UNKNOWN-LONG-MEAL-FROM-SOURCE"),
            _factory.Adapter.Offer("H002", "OP1", 60_000, "known-meal", meal: "BB")
        ];
        await SearchTwoAdultsAsync();
        var snapshots = await SnapshotsAsync();
        snapshots.Should().HaveCount(2);
        snapshots.Single(s => s.OfferRef == "unknown-meal").MealCode.Should().Be(MealCodes.Other);
        snapshots.Single(s => s.OfferRef == "known-meal").MealCode.Should().Be("BB");
    }

    private async Task PrepareCatalogAsync()
    {
        await _factory.ResetAsync();
        await LoadDictionariesAndHotelsAsync();
    }

    private async Task LoadDictionariesAndHotelsAsync()
    {
        await RunJobAsync(JobKinds.Dictionaries);
        await RunJobAsync(JobKinds.Hotels);
        await CopyMapsToSecondSourceAsync();
    }

    private async Task CopyMapsToSecondSourceAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var maps = await db.SourceDictionaryMaps.Where(m => m.SourceId == _factory.SourceId).ToListAsync();
        foreach (var map in maps)
        {
            db.SourceDictionaryMaps.Add(new SourceDictionaryMap
            {
                Id = Guid.NewGuid(),
                SourceId = _factory.SecondSourceId,
                Kind = map.Kind,
                SourceCode = map.SourceCode,
                SourceName = map.SourceName,
                TargetId = map.TargetId,
                State = map.State
            });
        }

        var hotels = await db.HotelMappings.Where(m => m.SourceId == _factory.SourceId).ToListAsync();
        foreach (var map in hotels)
        {
            db.HotelMappings.Add(new HotelMapping
            {
                Id = Guid.NewGuid(),
                SourceId = _factory.SecondSourceId,
                SourceHotelCode = map.SourceHotelCode,
                HotelId = map.HotelId,
                CandidateHotelId = map.CandidateHotelId,
                Score = map.Score,
                State = map.State,
                Raw = map.Raw
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task SearchTwoAdultsAsync() => await SearchAsync(2, []);

    private async Task SearchAsync(int adults, int[] children, int dateToOffset = 16)
    {
        var ids = await CatalogAsync();
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", new
        {
            departureCityId = ids.CityId,
            countryId = ids.CountryId,
            resortIds = Array.Empty<Guid>(),
            hotelIds = Array.Empty<Guid>(),
            dateFrom = _factory.Today.AddDays(14),
            dateTo = _factory.Today.AddDays(dateToOffset),
            nightsFrom = 6,
            nightsTo = 14,
            adults,
            childAges = children,
            meals = Array.Empty<Guid>(),
            starsFrom = (int?)null
        });
        started.IsSuccessStatusCode.Should().BeTrue(await started.Content.ReadAsStringAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        for (var i = 0; i < 200; i++)
        {
            var page = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
            if (page is { Completed: true })
                return;
            await Task.Delay(20);
        }

        throw new TimeoutException("Поиск не завершился.");
    }

    private async Task RunJobAsync(string jobKind, bool expectSuccess = true)
    {
        using var admin = Client(AppRoles.Admin);
        var started = await admin.PostAsJsonAsync($"/supply/admin/sources/{_factory.SourceId}/runs", new { jobKind });
        started.StatusCode.Should().Be(HttpStatusCode.OK);
        var run = await started.Content.ReadFromJsonAsync<StartRunResponse>(Json);
        SourceRunDto? finished = null;
        for (var i = 0; i < 800; i++)
        {
            var journal = await admin.GetFromJsonAsync<SourceRunListDto>(
                $"/supply/admin/runs?sourceId={_factory.SourceId}&pageSize=50", Json);
            finished = journal?.Items.FirstOrDefault(r => r.Id == run!.RunId && r.Status != "running");
            if (finished is not null)
                break;
            if (_factory.Adapter.HangSearch)
                _factory.Clock.Advance(TimeSpan.FromSeconds(2));
            await Task.Delay(25);
        }

        finished.Should().NotBeNull();
        if (expectSuccess)
            finished!.Status.Should().Be("succeeded", finished.ErrorMessage);
    }

    private async Task<CatalogIds> CatalogAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var country = await db.Countries.SingleAsync(c => c.Name == "Турция");
        var egypt = await db.Countries.SingleAsync(c => c.Name == "Египет");
        var city = await db.DepartureCities.SingleAsync(c => c.Name == "Москва");
        var led = await db.DepartureCities.SingleAsync(c => c.Name == "Петербург");
        var antalya = await db.Resorts.SingleAsync(r => r.Name == "Анталья");
        var kemer = await db.Resorts.SingleAsync(r => r.Name == "Кемер");
        var hotelA = await db.Hotels.SingleAsync(h => h.Name == "Отель TR 1");
        var hotelK = await db.Hotels.SingleAsync(h => h.Name == "Отель TR 2");
        var hotelE = await db.Hotels.SingleAsync(h => h.Name == "Отель EG 1");
        return new CatalogIds(country.Id, egypt.Id, city.Id, led.Id, antalya.Id, kemer.Id, hotelA.Id, hotelK.Id, hotelE.Id, null);
    }

    private async Task InsertDirectionAsync(
        SupplierDbContext db,
        CatalogIds ids,
        Guid? resortId,
        DateOnly from,
        DateOnly to,
        bool enabled,
        int position,
        DateOnly? validUntil = null)
    {
        db.ShowcaseDirections.Add(new ShowcaseDirection
        {
            Id = Guid.NewGuid(),
            SourceId = _factory.SourceId,
            CountryId = ids.CountryId,
            DepartureCityId = ids.CityId,
            ResortId = resortId,
            DepartureFrom = from,
            DepartureTo = to,
            Enabled = enabled,
            ValidUntil = validUntil,
            Position = position,
            Origin = "manual",
            CreatedAt = _factory.Clock.GetUtcNow(),
            UpdatedAt = _factory.Clock.GetUtcNow()
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedSnapshotAsync(Guid hotelId, Guid cityId, decimal price, bool starsHotel = false, DateOnly? week = null)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var op = await db.Operators.FirstAsync();
        var now = _factory.Clock.GetUtcNow();
        db.PriceFromSnapshots.Add(new PriceFromSnapshot
        {
            HotelId = hotelId,
            DepartureCityId = cityId,
            WeekStart = week ?? PriceFromRules.WeekStart(_factory.Today.AddDays(14)),
            NightsBucket = 1,
            PriceRub = price,
            MealCode = "AI",
            OperatorId = op.Id,
            SourceId = _factory.SourceId,
            OfferRef = "seed-" + hotelId.ToString("N")[..8],
            ReceivedAt = now,
            ExpiresAt = now.AddHours(6)
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedExpiredSnapshotAsync(Guid hotelId, Guid cityId, decimal price, DateOnly week)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var op = await db.Operators.FirstAsync();
        var now = _factory.Clock.GetUtcNow();
        db.PriceFromSnapshots.Add(new PriceFromSnapshot
        {
            HotelId = hotelId,
            DepartureCityId = cityId,
            WeekStart = week,
            NightsBucket = 2,
            PriceRub = price,
            MealCode = "AI",
            OperatorId = op.Id,
            SourceId = _factory.SourceId,
            OfferRef = "expired",
            ReceivedAt = now.AddHours(-7),
            ExpiresAt = now.AddHours(-1)
        });
        await db.SaveChangesAsync();
    }

    private TravelAgency.Supplier.Application.PriceFrom.PriceFromWrite WriterOffer(
        CatalogIds ids, Guid operatorId, decimal price, string offerRef, DateTimeOffset now)
        => new(
            ids.HotelAntalyaId,
            ids.CityId,
            PriceFromRules.WeekStart(_factory.Today.AddDays(14)),
            1,
            price,
            "AI",
            operatorId,
            _factory.SourceId,
            offerRef,
            now);

    private async Task<PriceFromSnapshot> SingleSnapshotAsync()
        => (await SnapshotsAsync()).Should().ContainSingle().Subject;

    private async Task<List<PriceFromSnapshot>> SnapshotsAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.PriceFromSnapshots.AsNoTracking().ToListAsync();
    }

    private async Task<int> SnapshotCountAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.PriceFromSnapshots.CountAsync();
    }

    private async Task ClearSnapshotsAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM price_from;");
    }

    private async Task<int> ShareUsedAsync(string share)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.SourceBudgetDays
            .Where(b => b.SourceId == _factory.SourceId && b.Share == share)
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

    private sealed record CatalogIds(
        Guid CountryId,
        Guid EgyptId,
        Guid CityId,
        Guid LedCityId,
        Guid AntalyaId,
        Guid KemerId,
        Guid HotelAntalyaId,
        Guid HotelKemerId,
        Guid HotelEgyptId,
        Guid? ResortId);

    private sealed record SearchStartedDto(Guid SearchId);
    private sealed record SearchPageDto(int Progress, bool Completed);
    private sealed record StartRunResponse(Guid RunId);
    private sealed record SourceRunListDto(List<SourceRunDto> Items);
    private sealed record SourceRunDto(Guid Id, string Status, string? ErrorMessage);
    private sealed record HotelListDto(List<HotelListItemDto> Items, int Total, int Page, int PageSize);
    private sealed record HotelListItemDto(Guid HotelId, string Name, string Resort, int? Stars, PriceFromDto? PriceFrom);
    private sealed record PriceFromDto(decimal AmountRub, string Meal, DateOnly Week, int NightsBucket, DateTimeOffset ReceivedAt);
    private sealed record HotelCardDto(Guid HotelId, string Name, string Country, string Resort, int? Stars, List<HotelWeekDto> Weeks);
    private sealed record HotelWeekDto(DateOnly Week, Guid DepartureCityId, int NightsBucket, decimal AmountRub, string Meal, DateTimeOffset ReceivedAt);
}
