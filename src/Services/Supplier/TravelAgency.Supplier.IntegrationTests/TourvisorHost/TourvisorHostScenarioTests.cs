using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Application.Hotels;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.IntegrationTests.TourvisorHost;

public sealed class TourvisorHostScenarioTests : IClassFixture<TourvisorHostApiFactory>
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly TourvisorHostApiFactory _factory;

    public TourvisorHostScenarioTests(TourvisorHostApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Tk3_Host_DoesNotCallNewMethods_WhenAdapterLacksCapabilities()
    {
        await _factory.ResetAsync(tourvisorEnabled: false, demoEnabled: true);
        await FillDemoCatalogAsync();
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await DemoQueryAsync());
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        var page = await WaitCompletedAsync(client, searchId);
        page.Offers.Should().NotBeEmpty();

        using var loggedIn = Client(AppRoles.Client);
        var actualize = await loggedIn.PostAsync($"/supply/offers/{page.Offers[0].OfferId}/actualize", null);
        actualize.StatusCode.Should().Be(HttpStatusCode.OK);

        using var admin = Client(AppRoles.Admin);
        await RunJobAsync(admin, _factory.DemoAggregatorId, JobKinds.Dictionaries);
        await RunJobAsync(admin, _factory.DemoAggregatorId, JobKinds.Hotels);

        _factory.DemoAggregator.HotelDetailsCalls.Should().Be(0);
        _factory.DemoAggregator.TourDetailsCalls.Should().Be(0);
        _factory.DemoPricelist.HotelDetailsCalls.Should().Be(0);
        _factory.DemoPricelist.TourDetailsCalls.Should().Be(0);
        var registry = _factory.Services.GetRequiredService<ISourceRegistry>();
        registry.FindAdapter("demo-aggregator")!.Capabilities.HasFlag(SourceCapabilities.HotelDetails).Should().BeFalse();
    }

    [Fact]
    public async Task Tk5_DemoSources_KeepSearchCursorActualizeAndCatalog()
    {
        await _factory.ResetAsync(tourvisorEnabled: false, demoEnabled: true);
        await FillDemoCatalogAsync();
        using var anonymous = Anonymous();
        var started = await anonymous.PostAsJsonAsync("/supply/searches", await DemoQueryAsync());
        started.StatusCode.Should().BeOneOf(HttpStatusCode.Accepted, HttpStatusCode.OK);
        var body = await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json);
        body.Should().NotBeNull();
        var page = await WaitCompletedAsync(anonymous, body!.SearchId);
        page.Offers.Should().NotBeEmpty();
        if (!string.IsNullOrWhiteSpace(page.Cursor))
        {
            var next = await anonymous.GetAsync($"/supply/searches/{body.SearchId}?after={Uri.EscapeDataString(page.Cursor)}");
            next.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using var client = Client(AppRoles.Client);
        var actualize = await client.PostAsync($"/supply/offers/{page.Offers[0].OfferId}/actualize", null);
        actualize.StatusCode.Should().Be(HttpStatusCode.OK);

        var countries = await anonymous.GetFromJsonAsync<List<DictionaryItemDto>>("/supply/dictionaries/countries");
        countries.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Tk6_DemoAggregator_ChargesBudgetForStartAndEachPoll()
    {
        await _factory.ResetAsync(tourvisorEnabled: false, demoEnabled: true);
        await FillDemoCatalogAsync();
        var before = await ShareUsedAsync(_factory.DemoAggregatorId, BudgetShareNames.Visitors);
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await DemoQueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        await WaitCompletedAsync(client, searchId);
        var after = await ShareUsedAsync(_factory.DemoAggregatorId, BudgetShareNames.Visitors);
        after.Should().BeGreaterThan(before + 1);
    }

    [Fact]
    public async Task Tk8_DisabledDemo_ManualAndScheduledJobsDoNotRun_SearchSkipsSource()
    {
        await _factory.ResetAsync(tourvisorEnabled: false, demoEnabled: true);
        await FillDemoCatalogAsync();
        await SetEnabledAsync(_factory.DemoAggregatorId, false);

        using var admin = Client(AppRoles.Admin);
        var dict = await admin.PostAsJsonAsync($"/supply/admin/sources/{_factory.DemoAggregatorId}/runs",
            new StartRunRequest(JobKinds.Dictionaries));
        dict.StatusCode.Should().Be(HttpStatusCode.OK);
        var hotels = await admin.PostAsJsonAsync($"/supply/admin/sources/{_factory.DemoAggregatorId}/runs",
            new StartRunRequest(JobKinds.Hotels));
        hotels.StatusCode.Should().Be(HttpStatusCode.OK);
        await WaitRunFinishedAsync(admin, _factory.DemoAggregatorId);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var failed = await db.Runs.Where(r => r.SourceId == _factory.DemoAggregatorId
                && (r.JobKind == JobKinds.Dictionaries || r.JobKind == JobKinds.Hotels)
                && r.Status == "failed").CountAsync();
            failed.Should().BeGreaterThan(0);
        }

        await MakeSchedulesDueAsync(_factory.DemoAggregatorId);
        var runsBeforeTick = await CountRunsAsync(_factory.DemoAggregatorId);
        await TickSchedulerAsync();
        (await CountRunsAsync(_factory.DemoAggregatorId)).Should().Be(runsBeforeTick);

        var starts = _factory.DemoAggregator.StartSearchCalls;
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await DemoQueryAsync());
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        var page = await WaitCompletedAsync(client, searchId);
        page.Offers.Should().NotBeEmpty();
        _factory.DemoAggregator.StartSearchCalls.Should().Be(starts);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            (await db.SearchOffers.CountAsync(o => o.SessionId == searchId && o.SourceId == _factory.DemoAggregatorId))
                .Should().Be(0);
        }
    }

    [Fact]
    public async Task Tk10_TourvisorSearch_ChargesOneStart_PollsDoNotChargeDailyBudget()
    {
        await PrepareTourvisorOnlyAsync();
        var before = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors);
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await TourvisorQueryAsync());
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        await WaitCompletedAsync(client, searchId);
        _factory.Tourvisor.StartSearchCalls.Should().Be(1);
        _factory.Tourvisor.PollSearchCalls.Should().BeGreaterThan(1);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(before + 1);
    }

    [Fact]
    public async Task Tk11_Tourvisor_ReservesAllStarts_CancelReleasesUnsent()
    {
        await PrepareTourvisorOnlyAsync();
        _factory.Tourvisor.EstimateStarts = 3;
        var host = _factory.Services.GetRequiredService<ISourceHost>();
        var query = new SourceSearchQuery("MOW", "TR", [], [], _factory.Today.AddDays(14), _factory.Today.AddDays(21),
            7, 10, 2, [], ["AI"], 3);

        var before = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors);
        await host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Visitors, "StartSearch",
            SourceCapabilities.OnlineSearch, (a, ct) => a.StartSearchAsync(query, ct), CancellationToken.None, 3);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(before + 3);

        _factory.Tourvisor.HoldAfterFirstStart = true;
        _factory.Tourvisor.StartHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        var beforeCancel = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors);
        var pending = host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Visitors, "StartSearch",
            SourceCapabilities.OnlineSearch, (a, ct) => a.StartSearchAsync(query, ct), cts.Token, 3);
        await WaitUntilAsync(() => _factory.Tourvisor.SearchStarts >= 4);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(beforeCancel + 3);
        cts.Cancel();
        _factory.Tourvisor.StartHold.TrySetCanceled();
        var cancelled = async () => await pending;
        await cancelled.Should().ThrowAsync<OperationCanceledException>();
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(beforeCancel + 1);
    }

    [Fact]
    public async Task Tk12_Tourvisor_InsufficientBudget_RejectsWithoutCallingSource()
    {
        await PrepareTourvisorOnlyAsync(dailyBudget: 3000, visitorUsed: 1798);
        _factory.Tourvisor.EstimateStarts = 3;
        var host = _factory.Services.GetRequiredService<ISourceHost>();
        var query = new SourceSearchQuery("MOW", "TR", [], [], _factory.Today.AddDays(14), _factory.Today.AddDays(21),
            7, 10, 2, [], ["AI"], 3);
        var starts = _factory.Tourvisor.StartSearchCalls;
        var call = async () => await host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Visitors, "StartSearch",
            SourceCapabilities.OnlineSearch, (a, ct) => a.StartSearchAsync(query, ct), CancellationToken.None, 3);
        await call.Should().ThrowAsync<SourceBudgetExceededException>();
        _factory.Tourvisor.StartSearchCalls.Should().Be(starts);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(1798);
    }

    [Fact]
    public async Task Tk13_Tourvisor_DictionariesHotelsDetailsTour_DoNotChargeDailyBudget()
    {
        await PrepareTourvisorOnlyAsync();
        var host = _factory.Services.GetRequiredService<ISourceHost>();
        var visitors = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors);
        var background = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Background);
        var actualize = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Actualization);

        await host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Background, "GetDictionary",
            SourceCapabilities.Dictionaries, (a, ct) => a.GetDictionaryAsync(DictionaryKind.Countries, null, ct),
            CancellationToken.None);
        await host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Background, "GetHotels",
            SourceCapabilities.Hotels, (a, ct) => a.GetHotelsAsync(null, null, ct), CancellationToken.None);
        await host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Background, "GetHotelDetails",
            SourceCapabilities.HotelDetails, (a, ct) => a.GetHotelDetailsAsync("H001", ct), CancellationToken.None);
        await host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Visitors, "GetTour",
            SourceCapabilities.TourDetails, (a, ct) => a.GetTourAsync(new SourceOfferRef("ref-a"), ct),
            CancellationToken.None);

        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(visitors);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Background)).Should().Be(background);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Actualization)).Should().Be(actualize);
        _factory.Tourvisor.HttpCalls.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Tk14_Tourvisor_Actualize_ChargesActualizationShareOnly()
    {
        await PrepareTourvisorOnlyAsync();
        var offerId = await SearchOfferIdAsync();
        var visitors = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors);
        var background = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Background);
        var actualize = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Actualization);
        using var client = Client(AppRoles.Client);
        var response = await client.PostAsync($"/supply/offers/{offerId}/actualize", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Actualization)).Should().Be(actualize + 1);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(visitors);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Background)).Should().Be(background);
    }

    [Fact]
    public async Task Tk15_Tourvisor_ContinueSearch_ChargesDailyBudgetOnce()
    {
        await PrepareTourvisorOnlyAsync();
        var host = _factory.Services.GetRequiredService<ISourceHost>();
        var before = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors);
        await host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Visitors, "ContinueSearch",
            SourceCapabilities.OnlineSearch,
            (a, ct) => a.ContinueSearchAsync(new SearchHandle("s", TourvisorHostApiFactory.NoonMoscowUtc), ct),
            CancellationToken.None);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(before + 1);
        _factory.Tourvisor.ContinueCalls.Should().Be(1);
    }

    [Fact]
    public async Task Tk16_Tourvisor_RetryChargesAgain_FailedAttemptStaysCharged()
    {
        await PrepareTourvisorOnlyAsync();
        _factory.Tourvisor.FailFirstStart = true;
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await TourvisorQueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        await WaitCompletedAsync(client, searchId);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().BeGreaterThanOrEqualTo(2);

        var offerId = await FirstOfferIdAsync(searchId);
        _factory.Tourvisor.FailFirstActualize = true;
        var actualizeBefore = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Actualization);
        using var user = Client(AppRoles.Client);
        var actualizeTask = user.PostAsync($"/supply/offers/{offerId}/actualize", null);
        await PumpClockAsync(actualizeTask);
        var actualize = await actualizeTask;
        actualize.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Actualization)).Should().Be(actualizeBefore + 2);
    }

    [Fact]
    public async Task Tk17_Tourvisor_BackgroundSearch_ChargesBackgroundShare()
    {
        await PrepareTourvisorOnlyAsync();
        using var admin = Client(AppRoles.Admin);
        var visitors = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors);
        var host = _factory.Services.GetRequiredService<ISourceHost>();
        var query = new SourceSearchQuery("MOW", "TR", [], [], _factory.Today.AddDays(14), _factory.Today.AddDays(21),
            7, 10, 2, [], ["AI"], 3);
        await host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Background, "StartSearch",
            SourceCapabilities.OnlineSearch, (a, ct) => a.StartSearchAsync(query, ct), CancellationToken.None, 1);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Background)).Should().BeGreaterThan(0);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(visitors);
    }

    [Fact]
    public async Task Tk18_Tourvisor_ConcurrentReserve_OnlyOneSucceeds()
    {
        await PrepareTourvisorOnlyAsync(visitorUsed: 1799);
        var host = _factory.Services.GetRequiredService<ISourceHost>();
        var query = new SourceSearchQuery("MOW", "TR", [], [], _factory.Today.AddDays(14), _factory.Today.AddDays(21),
            7, 10, 2, [], ["AI"], 3);
        var first = host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Visitors, "StartSearch",
            SourceCapabilities.OnlineSearch, (a, ct) => a.StartSearchAsync(query, ct), CancellationToken.None, 1);
        var second = host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Visitors, "StartSearch",
            SourceCapabilities.OnlineSearch, (a, ct) => a.StartSearchAsync(query, ct), CancellationToken.None, 1);
        var results = await Task.WhenAll(Wrap(first), Wrap(second));
        results.Count(r => r).Should().Be(1);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(1800);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Background)).Should().Be(0);
    }

    [Fact]
    public async Task Tk22_Tourvisor_MinuteWindow_CountsEveryHttpRequestAndRetry()
    {
        await PrepareTourvisorOnlyAsync();
        _factory.Tourvisor.HttpPerPoll = 2;
        var host = (SourceHost)_factory.Services.GetRequiredService<ISourceHost>();
        host.ResetLimitsForTests();
        var windowBefore = host.SearchWindowCountForTests(_factory.TourvisorId);
        var httpBeforePoll = _factory.Tourvisor.HttpCalls;
        await host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Visitors, "PollSearch",
            SourceCapabilities.OnlineSearch,
            (a, ct) => a.PollSearchAsync(new SearchHandle("missing", TourvisorHostApiFactory.NoonMoscowUtc), ct),
            CancellationToken.None);
        var pollHttp = _factory.Tourvisor.HttpCalls - httpBeforePoll;
        pollHttp.Should().Be(2);
        host.SearchWindowCountForTests(_factory.TourvisorId).Should().Be(windowBefore + pollHttp);

        _factory.Tourvisor.FailFirstStart = true;
        var query = new SourceSearchQuery("MOW", "TR", [], [], _factory.Today.AddDays(14), _factory.Today.AddDays(21),
            7, 10, 2, [], ["AI"], 3);
        var windowBeforeRetry = host.SearchWindowCountForTests(_factory.TourvisorId);
        var httpBeforeStart = _factory.Tourvisor.HttpCalls;
        var start = host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Visitors, "StartSearch",
            SourceCapabilities.OnlineSearch, (a, ct) => a.StartSearchAsync(query, ct), CancellationToken.None, 1);
        await PumpClockAsync(start);
        var startHttp = _factory.Tourvisor.HttpCalls - httpBeforeStart;
        startHttp.Should().BeGreaterThanOrEqualTo(2);
        host.SearchWindowCountForTests(_factory.TourvisorId).Should().Be(windowBeforeRetry + startHttp);
    }

    [Fact]
    public async Task Tk25_Migration_KeepsExistingHotelsSearchAndDictionaries()
    {
        await _factory.ResetAsync(tourvisorEnabled: false, demoEnabled: true);
        await FillDemoCatalogAsync();
        using var anonymous = Anonymous();
        var countries = await anonymous.GetFromJsonAsync<List<DictionaryItemDto>>("/supply/dictionaries/countries");
        countries.Should().NotBeNullOrEmpty();
        var started = await anonymous.PostAsJsonAsync("/supply/searches", await DemoQueryAsync());
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        (await db.Hotels.CountAsync()).Should().BeGreaterThan(0);
        (await db.HotelMappings.CountAsync()).Should().BeGreaterThan(0);
        var mapping = await db.HotelMappings.FirstAsync();
        mapping.Should().NotBeNull();
        mapping.Description.Should().BeNull();
        mapping.DetailsLatitude.Should().BeNull();
        mapping.DetailsLongitude.Should().BeNull();
        mapping.RoomTypes.Should().BeNull();
        (await ColumnNullableAsync(db, "hotel_mappings", "description")).Should().BeTrue();
        (await ColumnNullableAsync(db, "hotel_mappings", "details_latitude")).Should().BeTrue();
        (await ColumnNullableAsync(db, "hotel_mappings", "details_longitude")).Should().BeTrue();
        (await ColumnNullableAsync(db, "hotel_mappings", "room_types")).Should().BeTrue();
        (await TableExistsAsync(db, "hotel_mapping_photos")).Should().BeTrue();
    }

    [Fact]
    public async Task Tk26_HotelDetails_AreStoredPerSource()
    {
        await PrepareTourvisorOnlyAsync();
        var store = _factory.Services.GetRequiredService<IHotelDetailsStore>();
        var (hotelId, mapA, mapB, sourceA, sourceB) = await TwoSourceHotelAsync();
        await store.SaveAsync(sourceA, "A1", new HotelDetails("A1", "Описание A", 1, 2,
            [new HotelRoomType("A", "Номер A")], ["https://a.example/1.jpg"]), CancellationToken.None);
        await store.SaveAsync(sourceB, "B1", new HotelDetails("B1", "Описание B", 3, 4,
            [new HotelRoomType("B", "Номер B")], ["https://b.example/1.jpg"]), CancellationToken.None);

        var a = await store.GetAsync(sourceA, "A1", CancellationToken.None);
        var b = await store.GetAsync(sourceB, "B1", CancellationToken.None);
        a!.Description.Should().Be("Описание A");
        b!.Description.Should().Be("Описание B");
        a.PhotoUrls.Should().Equal("https://a.example/1.jpg");
        hotelId.Should().NotBeEmpty();
        mapA.Should().NotBeEmpty();
        mapB.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Tk27_SelectsDetailsOfEnabledSourceWithSmallerPriority()
    {
        await PrepareTourvisorOnlyAsync();
        var store = _factory.Services.GetRequiredService<IHotelDetailsStore>();
        var (hotelId, _, _, sourceA, sourceB) = await TwoSourceHotelAsync(priorityA: 10, priorityB: 50, enabledA: true, enabledB: true);
        await store.SaveAsync(sourceA, "A1", new HotelDetails("A1", "Приоритет A", 1, 2,
            [new HotelRoomType("A", "Номер A")], ["https://a.example/1.jpg"]), CancellationToken.None);
        await store.SaveAsync(sourceB, "B1", new HotelDetails("B1", "Приоритет B", 3, 4,
            [new HotelRoomType("B", "Номер B")], ["https://b.example/1.jpg"]), CancellationToken.None);
        var selected = await store.SelectForHotelAsync(hotelId, CancellationToken.None);
        selected.Should().NotBeNull();
        selected!.Description.Should().Be("Приоритет A");
        selected.SourceId.Should().Be(sourceA);
    }

    [Fact]
    public async Task Tk28_DisabledSourceDetails_AreSkippedThenRestored_WithoutDelete()
    {
        await PrepareTourvisorOnlyAsync();
        var store = _factory.Services.GetRequiredService<IHotelDetailsStore>();
        var (hotelId, _, _, sourceA, sourceB) = await TwoSourceHotelAsync(priorityA: 10, priorityB: 50, enabledA: false, enabledB: true);
        await store.SaveAsync(sourceA, "A1", new HotelDetails("A1", "Приоритет A", 1, 2,
            [new HotelRoomType("A", "Номер A")], ["https://a.example/1.jpg"]), CancellationToken.None);
        await store.SaveAsync(sourceB, "B1", new HotelDetails("B1", "Приоритет B", 3, 4,
            [new HotelRoomType("B", "Номер B")], ["https://b.example/1.jpg"]), CancellationToken.None);

        var selected = await store.SelectForHotelAsync(hotelId, CancellationToken.None);
        selected!.Description.Should().Be("Приоритет B");
        (await store.GetAsync(sourceA, "A1", CancellationToken.None))!.Description.Should().Be("Приоритет A");

        await SetEnabledAsync(sourceA, true);
        selected = await store.SelectForHotelAsync(hotelId, CancellationToken.None);
        selected!.Description.Should().Be("Приоритет A");
        (await store.GetAsync(sourceA, "A1", CancellationToken.None)).Should().NotBeNull();
    }

    [Fact]
    public async Task Tk29_Rollback_RemovesOnlyAddedDetailsAndPhotoLinks()
    {
        await PrepareTourvisorOnlyAsync();
        var store = _factory.Services.GetRequiredService<IHotelDetailsStore>();
        await store.SaveAsync(_factory.TourvisorId, "H001", new HotelDetails("H001", "Описание", 1, 2,
            [new HotelRoomType("STD", "Стандарт")], ["https://src.example/1.jpg"]), CancellationToken.None);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var hotels = await db.Hotels.CountAsync();
        var maps = await db.HotelMappings.CountAsync();
        var migrator = db.GetInfrastructure().GetRequiredService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        try
        {
            await migrator.MigrateAsync("20261230083929_AddShowcaseDirectionStaff");
            (await db.Hotels.CountAsync()).Should().Be(hotels);
            (await db.HotelMappings.CountAsync()).Should().Be(maps);
            (await ColumnExistsAsync(db, "hotel_mappings", "description")).Should().BeFalse();
            (await ColumnExistsAsync(db, "hotel_mappings", "details_latitude")).Should().BeFalse();
            (await ColumnExistsAsync(db, "hotel_mappings", "details_longitude")).Should().BeFalse();
            (await ColumnExistsAsync(db, "hotel_mappings", "room_types")).Should().BeFalse();
            (await TableExistsAsync(db, "hotel_mapping_photos")).Should().BeFalse();
        }
        finally
        {
            await migrator.MigrateAsync();
        }
    }

    [Fact]
    public async Task Tk30_DisabledTourvisor_AllowsManualDictionariesHotelsAndHotelDetails()
    {
        await _factory.ResetAsync(tourvisorEnabled: false, demoEnabled: true);
        using var admin = Client(AppRoles.Admin);
        foreach (var job in new[] { JobKinds.Dictionaries, JobKinds.Hotels, JobKinds.HotelDetails })
        {
            var started = await admin.PostAsJsonAsync($"/supply/admin/sources/{_factory.TourvisorId}/runs",
                new StartRunRequest(job));
            started.StatusCode.Should().Be(HttpStatusCode.OK);
            var run = await started.Content.ReadFromJsonAsync<StartRunResponse>();
            var finished = await WaitRunAsync(admin, _factory.TourvisorId, run!.RunId);
            if (job != JobKinds.HotelDetails)
                finished.Status.Should().Be("succeeded", finished.ErrorMessage);
            else
                finished.ErrorKind.Should().NotBe("disabled");
        }

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        (await db.Countries.CountAsync()).Should().BeGreaterThan(0);
        (await db.Hotels.CountAsync()).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Tk31_DisabledTourvisor_SearchActualizeScheduleAndHealthStayUnavailable()
    {
        await PrepareTourvisorOnlyAsync();
        var offerId = await SearchOfferIdAsync();
        await SetEnabledAsync(_factory.TourvisorId, false);
        await SetEnabledAsync(_factory.DemoAggregatorId, true);
        await SetEnabledAsync(_factory.DemoPricelistId, true);
        await FillDemoCatalogAsync();

        var starts = _factory.Tourvisor.StartSearchCalls;
        using var anonymous = Anonymous();
        var started = await anonymous.PostAsJsonAsync("/supply/searches", await DemoQueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        await WaitCompletedAsync(anonymous, searchId);
        _factory.Tourvisor.StartSearchCalls.Should().Be(starts);

        using var client = Client(AppRoles.Client);
        var actualize = await client.PostAsync($"/supply/offers/{offerId}/actualize", null);
        actualize.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.NotFound, HttpStatusCode.Conflict);

        await MakeSchedulesDueAsync(_factory.TourvisorId);
        var runsBeforeTick = await CountRunsAsync(_factory.TourvisorId);
        await TickSchedulerAsync();
        (await CountRunsAsync(_factory.TourvisorId)).Should().Be(runsBeforeTick);
        using var admin = Client(AppRoles.Admin);
        var health = await admin.PostAsJsonAsync($"/supply/admin/sources/{_factory.TourvisorId}/runs",
            new StartRunRequest(JobKinds.Health));
        health.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk32_DisabledTourvisorLoad_RequiresAdmin()
    {
        await _factory.ResetAsync(tourvisorEnabled: false, demoEnabled: true);
        using var anonymous = Anonymous();
        (await anonymous.PostAsJsonAsync($"/supply/admin/sources/{_factory.TourvisorId}/runs",
            new StartRunRequest(JobKinds.Dictionaries))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var manager = Client(AppRoles.Manager);
        (await manager.PostAsJsonAsync($"/supply/admin/sources/{_factory.TourvisorId}/runs",
            new StartRunRequest(JobKinds.Dictionaries))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var client = Client(AppRoles.Client);
        (await client.PostAsJsonAsync($"/supply/admin/sources/{_factory.TourvisorId}/runs",
            new StartRunRequest(JobKinds.Dictionaries))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var admin = Client(AppRoles.Admin);
        (await admin.PostAsJsonAsync($"/supply/admin/sources/{_factory.TourvisorId}/runs",
            new StartRunRequest(JobKinds.Dictionaries))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk33_DisabledTourvisor_DoesNotJoinSearchOrSpendBudget()
    {
        await _factory.ResetAsync(tourvisorEnabled: false, demoEnabled: true);
        await FillDemoCatalogAsync();
        var before = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors);
        var starts = _factory.Tourvisor.StartSearchCalls;
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await DemoQueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        var page = await WaitCompletedAsync(client, searchId);
        page.Offers.Should().NotBeEmpty();
        _factory.Tourvisor.StartSearchCalls.Should().Be(starts);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(before);
    }

    [Fact]
    public async Task Tk34_Tourvisor_FirstPoll_StoresOffersInArrivalOrder()
    {
        await PrepareTourvisorOnlyAsync();
        _factory.Tourvisor.PollScript =
        [
            [_factory.Tourvisor.Offer("A", 80_000, "ref-a"), _factory.Tourvisor.Offer("B", 70_000, "ref-b")],
            []
        ];
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await TourvisorQueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        await WaitUntilAsync(async () =>
        {
            var page = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
            return page is { Offers.Count: >= 2 };
        });

        var firstPage = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
        firstPage!.Offers.Select(o => o.RoomName).Should().Equal("A", "B");

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var offers = await db.SearchOffers.Where(o => o.SessionId == searchId).OrderBy(o => o.ArrivalSeq).ToListAsync();
        offers.Should().HaveCount(2);
        OfferRefs(offers).Should().Equal("ref-a", "ref-b");
        offers.Select(o => o.PriceRub).Should().Equal(80_000m, 70_000m);
    }

    [Fact]
    public async Task Tk35_Tourvisor_StoresOnlyNewOrChangedOffers_KeepsCursorOrder()
    {
        await PrepareTourvisorOnlyAsync();
        _factory.Tourvisor.AccumulateOffers = true;
        _factory.Tourvisor.HoldFromPoll(2);
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await TourvisorQueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;

        await WaitUntilAsync(async () => (await StoredOffersAsync(searchId)).Count == 2);
        var afterFirst = await StoredOffersAsync(searchId);
        afterFirst.Should().HaveCount(2);
        OfferRefs(afterFirst).Should().Equal("ref-a", "ref-b");
        var firstIds = afterFirst.Select(o => o.OfferId).ToList();
        var firstSeq = afterFirst.Select(o => o.ArrivalSeq).ToList();
        var firstReceived = afterFirst.ToDictionary(o => o.OfferId, o => o.ReceivedAt);

        _factory.Tourvisor.HoldFromPoll(3);
        _factory.Tourvisor.ReleasePolls();
        await WaitUntilAsync(() => _factory.Tourvisor.PollSearchCalls >= 2);
        await Task.Delay(40);
        var afterSecond = await StoredOffersAsync(searchId);
        afterSecond.Should().HaveCount(2);
        afterSecond.Select(o => o.OfferId).Should().Equal(firstIds);
        afterSecond.Select(o => o.ArrivalSeq).Should().Equal(firstSeq);
        afterSecond.Select(o => o.PriceRub).Should().Equal(80_000m, 70_000m);
        afterSecond.Should().OnlyContain(o => o.ReceivedAt == firstReceived[o.OfferId]);
        var afterSecondPage = await ReadPagesAsync(client, searchId);
        afterSecondPage.Select(o => o.OfferId).Should().Equal(firstIds);
        afterSecondPage.Select(o => o.OfferId).Should().OnlyHaveUniqueItems();

        _factory.Tourvisor.HoldFromPoll(4);
        _factory.Tourvisor.ReleasePolls();
        await WaitUntilAsync(async () => (await StoredOffersAsync(searchId)).Count == 3);
        var afterThird = await StoredOffersAsync(searchId);
        afterThird.Should().HaveCount(3);
        OfferRefs(afterThird).Should().Equal("ref-a", "ref-b", "ref-c");
        afterThird[0].OfferId.Should().Be(firstIds[0]);
        afterThird[1].OfferId.Should().Be(firstIds[1]);
        afterThird[0].ArrivalSeq.Should().Be(firstSeq[0]);
        afterThird[1].ArrivalSeq.Should().Be(firstSeq[1]);
        afterThird[0].PriceRub.Should().Be(80_000m);
        afterThird[0].ReceivedAt.Should().Be(firstReceived[firstIds[0]]);
        afterThird[1].PriceRub.Should().Be(65_000m);
        afterThird[2].PriceRub.Should().Be(60_000m);
        afterThird[2].ArrivalSeq.Should().BeGreaterThan(firstSeq[1]);

        var reread = await ReadPagesAsync(client, searchId);
        reread.Select(o => o.OfferId).Should().Equal(afterThird.Select(o => o.OfferId));
        reread.Select(o => o.OfferId).Should().OnlyHaveUniqueItems();
        reread.Select(o => o.PriceRub).Should().Equal(80_000m, 65_000m, 60_000m);
        _factory.Tourvisor.ReleasePolls();
    }

    [Fact]
    public async Task Tk36_DemoSearch_CursorAndRepeatPollKeepOffers()
    {
        await _factory.ResetAsync(tourvisorEnabled: false, demoEnabled: true);
        await FillDemoCatalogAsync();
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await DemoQueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        var first = await ReadAllOffersAsync(client, searchId);
        first.Should().NotBeEmpty();
        await Task.Delay(80);
        var second = await ReadAllOffersAsync(client, searchId);
        second.Select(o => o.OfferId).Should().Contain(first.Select(o => o.OfferId));
    }

    [Fact]
    public async Task Tk37_Actualize_RequiresLogin_DoesNotCallSourceAnonymously()
    {
        await PrepareTourvisorOnlyAsync();
        var offerId = await SearchOfferIdAsync();
        var calls = _factory.Tourvisor.ActualizeCalls;
        var budget = await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Actualization);
        using var anonymous = Anonymous();
        (await anonymous.PostAsync($"/supply/offers/{offerId}/actualize", null)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        _factory.Tourvisor.ActualizeCalls.Should().Be(calls);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Actualization)).Should().Be(budget);
        using var client = Client(AppRoles.Client);
        (await client.PostAsync($"/supply/offers/{offerId}/actualize", null)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk38_Guest_CanSearchWithoutAdmin()
    {
        await PrepareTourvisorOnlyAsync();
        using var guest = Anonymous();
        var started = await guest.PostAsJsonAsync("/supply/searches", await TourvisorQueryAsync());
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        var page = await guest.GetAsync($"/supply/searches/{searchId}");
        page.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk39_AdminSourcesAndRuns_RequireAdmin()
    {
        using var admin = Client(AppRoles.Admin);
        (await admin.GetAsync("/supply/admin/sources")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetAsync("/supply/admin/runs")).StatusCode.Should().Be(HttpStatusCode.OK);
        using var manager = Client(AppRoles.Manager);
        (await manager.GetAsync("/supply/admin/sources")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await manager.GetAsync("/supply/admin/runs")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var anonymous = Anonymous();
        (await anonymous.GetAsync("/supply/admin/sources")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync("/supply/admin/runs")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Tk40_TourvisorBudgetExhausted_KeepsAsyncSearchFormat_DoesNotCallSource()
    {
        await PrepareTourvisorOnlyAsync(visitorUsed: 1800);
        var starts = _factory.Tourvisor.StartSearchCalls;
        using var client = Anonymous();
        var query = await TourvisorQueryAsync();
        var started = await client.PostAsJsonAsync("/supply/searches", query);
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        await WaitCompletedAsync(client, searchId);
        _factory.Tourvisor.StartSearchCalls.Should().Be(starts);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(1800);

        var host = _factory.Services.GetRequiredService<ISourceHost>();
        var sourceQuery = new SourceSearchQuery("MOW", "TR", [], [], _factory.Today.AddDays(14), _factory.Today.AddDays(21),
            7, 10, 2, [], ["AI"], 3);
        var call = async () => await host.ExecuteAsync(_factory.TourvisorId, BudgetShareKind.Visitors, "StartSearch",
            SourceCapabilities.OnlineSearch, (a, ct) => a.StartSearchAsync(sourceQuery, ct), CancellationToken.None, 1);
        await call.Should().ThrowAsync<SourceBudgetExceededException>();

        var repeat = await client.PostAsJsonAsync("/supply/searches", query);
        repeat.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Accepted);
        _factory.Tourvisor.StartSearchCalls.Should().Be(starts);
        (await ShareUsedAsync(_factory.TourvisorId, BudgetShareNames.Visitors)).Should().Be(1800);
    }

    private async Task PrepareTourvisorOnlyAsync(int dailyBudget = 3000, int visitorUsed = 0)
    {
        await _factory.ResetAsync(tourvisorEnabled: true, demoEnabled: false, dailyBudget, visitorUsed);
        using var admin = Client(AppRoles.Admin);
        await RunJobAsync(admin, _factory.TourvisorId, JobKinds.Dictionaries);
        await RunJobAsync(admin, _factory.TourvisorId, JobKinds.Hotels);
    }

    private async Task FillDemoCatalogAsync()
    {
        using var admin = Client(AppRoles.Admin);
        await RunJobAsync(admin, _factory.DemoAggregatorId, JobKinds.Dictionaries);
        await RunJobAsync(admin, _factory.DemoAggregatorId, JobKinds.Hotels);
        await RunJobAsync(admin, _factory.DemoPricelistId, JobKinds.Dictionaries);
        await RunJobAsync(admin, _factory.DemoPricelistId, JobKinds.Hotels);
    }

    private async Task<Guid> SearchOfferIdAsync()
    {
        using var client = Anonymous();
        var started = await client.PostAsJsonAsync("/supply/searches", await TourvisorQueryAsync());
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        var page = await WaitCompletedAsync(client, searchId);
        page.Offers.Should().NotBeEmpty();
        return page.Offers[0].OfferId;
    }

    private async Task<Guid> FirstOfferIdAsync(Guid searchId)
    {
        using var client = Anonymous();
        var page = await WaitCompletedAsync(client, searchId);
        return page.Offers[0].OfferId;
    }

    private async Task<(Guid HotelId, Guid MapA, Guid MapB, Guid SourceA, Guid SourceB)> TwoSourceHotelAsync(
        int priorityA = 10, int priorityB = 50, bool enabledA = true, bool enabledB = true)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var country = await db.Countries.FirstAsync();
        var resort = await db.Resorts.FirstAsync();
        var hotel = new Domain.Entities.Hotel
        {
            Id = Guid.NewGuid(),
            Name = "Общий отель",
            NormalizedName = "общий отель",
            CountryId = country.Id,
            ResortId = resort.Id,
            Stars = 5
        };
        db.Hotels.Add(hotel);
        var sourceA = _factory.TourvisorId;
        var sourceB = _factory.DemoAggregatorId;
        var a = await db.Sources.SingleAsync(s => s.Id == sourceA);
        var b = await db.Sources.SingleAsync(s => s.Id == sourceB);
        a.Priority = priorityA;
        a.Enabled = enabledA;
        b.Priority = priorityB;
        b.Enabled = enabledB;
        var mapA = new Domain.Entities.HotelMapping
        {
            Id = Guid.NewGuid(),
            SourceId = sourceA,
            SourceHotelCode = "A1",
            HotelId = hotel.Id,
            State = "auto",
            Raw = "{}"
        };
        var mapB = new Domain.Entities.HotelMapping
        {
            Id = Guid.NewGuid(),
            SourceId = sourceB,
            SourceHotelCode = "B1",
            HotelId = hotel.Id,
            State = "auto",
            Raw = "{}"
        };
        db.HotelMappings.AddRange(mapA, mapB);
        await db.SaveChangesAsync();
        return (hotel.Id, mapA.Id, mapB.Id, sourceA, sourceB);
    }

    private async Task<List<SearchOffer>> StoredOffersAsync(Guid searchId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.SearchOffers.AsNoTracking()
            .Where(o => o.SessionId == searchId)
            .OrderBy(o => o.ArrivalSeq)
            .ToListAsync();
    }

    private static List<string> OfferRefs(IEnumerable<SearchOffer> offers) =>
        offers.Select(o => JsonSerializer.Deserialize<OfferStaffDto>(o.StaffJson, Json)!.SourceOfferRef).ToList();

    private async Task<List<OfferPublicDto>> ReadPagesAsync(HttpClient client, Guid searchId)
    {
        var page = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
        page.Should().NotBeNull();
        var offers = new List<OfferPublicDto>(page!.Offers);
        var cursor = page.Cursor;
        while (!string.IsNullOrWhiteSpace(cursor))
        {
            var next = await client.GetFromJsonAsync<SearchPageDto>(
                $"/supply/searches/{searchId}?after={Uri.EscapeDataString(cursor)}", Json);
            if (next is null || next.Offers.Count == 0)
                break;
            offers.AddRange(next.Offers);
            if (string.Equals(next.Cursor, cursor, StringComparison.Ordinal))
                break;
            cursor = next.Cursor;
        }

        return offers;
    }

    private async Task MakeSchedulesDueAsync(Guid sourceId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var schedules = await db.SourceSchedules.Where(s => s.SourceId == sourceId).ToListAsync();
        if (schedules.Count == 0)
        {
            db.SourceSchedules.AddRange(
                new SourceSchedule
                {
                    Id = Guid.NewGuid(),
                    SourceId = sourceId,
                    JobKind = JobKinds.Dictionaries,
                    IntervalMinutes = 60,
                    Enabled = true,
                    NextRunAt = _factory.Clock.GetUtcNow().AddMinutes(-1)
                },
                new SourceSchedule
                {
                    Id = Guid.NewGuid(),
                    SourceId = sourceId,
                    JobKind = JobKinds.Hotels,
                    IntervalMinutes = 60,
                    Enabled = true,
                    NextRunAt = _factory.Clock.GetUtcNow().AddMinutes(-1)
                });
        }
        else
        {
            foreach (var schedule in schedules)
            {
                schedule.Enabled = true;
                schedule.NextRunAt = _factory.Clock.GetUtcNow().AddMinutes(-1);
            }
        }

        await db.SaveChangesAsync();
    }

    private async Task<int> CountRunsAsync(Guid sourceId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.Runs.CountAsync(r => r.SourceId == sourceId);
    }

    private static async Task<bool> TableExistsAsync(SupplierDbContext db, string table)
    {
        var value = await ScalarAsync(db,
            "SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @name",
            ("name", table));
        return value is not null;
    }

    private static async Task<bool> ColumnExistsAsync(SupplierDbContext db, string table, string column)
        => await ColumnNullableAsync(db, table, column) is not null;

    private static async Task<bool?> ColumnNullableAsync(SupplierDbContext db, string table, string column)
    {
        var value = await ScalarAsync(db,
            """
            SELECT is_nullable FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name = @table AND column_name = @column
            """,
            ("table", table),
            ("column", column));
        return value is string text ? string.Equals(text, "YES", StringComparison.OrdinalIgnoreCase) : null;
    }

    private static async Task<object?> ScalarAsync(
        SupplierDbContext db, string sql, params (string Name, string Value)[] parameters)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        return await command.ExecuteScalarAsync();
    }

    private async Task TickSchedulerAsync()
    {
        var scheduler = new SourceSchedulerWorker(
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            _factory.Services.GetRequiredService<ISourceHost>(),
            _factory.Services.GetRequiredService<ISourceRegistry>(),
            _factory.Clock,
            _factory.Services.GetRequiredService<IOptions<SourceHostOptions>>(),
            NullLogger<SourceSchedulerWorker>.Instance);
        await scheduler.TickAsync(CancellationToken.None);
    }

    private async Task SetEnabledAsync(Guid sourceId, bool enabled)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var source = await db.Sources.SingleAsync(s => s.Id == sourceId);
        source.Enabled = enabled;
        await db.SaveChangesAsync();
        await _factory.Services.GetRequiredService<ISourceHost>().ReloadAsync(CancellationToken.None);
    }

    private async Task RunJobAsync(HttpClient admin, Guid sourceId, string job)
    {
        var started = await admin.PostAsJsonAsync($"/supply/admin/sources/{sourceId}/runs", new StartRunRequest(job));
        started.StatusCode.Should().Be(HttpStatusCode.OK);
        var run = await started.Content.ReadFromJsonAsync<StartRunResponse>();
        var finished = await WaitRunAsync(admin, sourceId, run!.RunId);
        finished.Status.Should().Be("succeeded", finished.ErrorMessage);
    }

    private async Task WaitRunFinishedAsync(HttpClient admin, Guid sourceId)
    {
        for (var i = 0; i < 80; i++)
        {
            var journal = await admin.GetFromJsonAsync<SourceRunListDto>($"/supply/admin/runs?sourceId={sourceId}&pageSize=50");
            if (journal?.Items.All(r => r.Status != "running") == true)
                return;
            await Task.Delay(50);
        }
    }

    private async Task<SourceRunDto> WaitRunAsync(HttpClient admin, Guid sourceId, Guid runId)
    {
        SourceRunDto? finished = null;
        for (var i = 0; i < 240; i++)
        {
            var journal = await admin.GetFromJsonAsync<SourceRunListDto>($"/supply/admin/runs?sourceId={sourceId}&pageSize=50");
            finished = journal?.Items.FirstOrDefault(r => r.Id == runId && r.Status != "running");
            if (finished is not null)
                return finished;
            await Task.Delay(50);
        }

        throw new TimeoutException("Запуск не завершился.");
    }

    private async Task<SearchPageDto> WaitCompletedAsync(HttpClient client, Guid searchId)
    {
        SearchPageDto? page = null;
        for (var i = 0; i < 250; i++)
        {
            page = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
            if (page is { Completed: true })
                return page;
            _factory.Clock.Advance(TimeSpan.FromSeconds(2));
            await Task.Delay(20);
        }

        throw new TimeoutException("Поиск не завершился.");
    }

    private async Task<List<OfferPublicDto>> ReadAllOffersAsync(HttpClient client, Guid searchId)
    {
        var page = await WaitCompletedAsync(client, searchId);
        var offers = new List<OfferPublicDto>(page.Offers);
        var cursor = page.Cursor;
        while (!string.IsNullOrWhiteSpace(cursor))
        {
            var next = await client.GetFromJsonAsync<SearchPageDto>(
                $"/supply/searches/{searchId}?after={Uri.EscapeDataString(cursor)}", Json);
            if (next is null || next.Offers.Count == 0)
                break;
            offers.AddRange(next.Offers);
            if (string.Equals(next.Cursor, cursor, StringComparison.Ordinal))
                break;
            cursor = next.Cursor;
        }

        return offers;
    }

    private async Task<int> ShareUsedAsync(Guid sourceId, string share)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.SourceBudgetDays
            .Where(b => b.SourceId == sourceId && b.Share == share)
            .Select(b => b.Used)
            .FirstOrDefaultAsync();
    }

    private async Task<object> DemoQueryAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var country = await db.Countries.FirstAsync(c => c.Name == "Турция");
        var city = await db.DepartureCities.FirstAsync(c => c.Name == "Москва");
        var from = _factory.Today.AddDays(14);
        return new
        {
            departureCityId = city.Id,
            countryId = country.Id,
            resortIds = Array.Empty<Guid>(),
            hotelIds = Array.Empty<Guid>(),
            dateFrom = from,
            dateTo = from.AddDays(7),
            nightsFrom = 7,
            nightsTo = 10,
            adults = 2,
            childAges = Array.Empty<int>(),
            meals = Array.Empty<Guid>(),
            starsFrom = (int?)null
        };
    }

    private Task<object> TourvisorQueryAsync() => DemoQueryAsync();

    private HttpClient Anonymous() => _factory.CreateClient();

    private HttpClient Client(string role)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(Guid.NewGuid(), role));
        return client;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (condition())
                return;
            await Task.Delay(20);
        }

        throw new TimeoutException("Условие теста не выполнилось.");
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (await condition())
                return;
            await Task.Delay(20);
        }

        throw new TimeoutException("Условие теста не выполнилось.");
    }

    private async Task PumpClockAsync(Task task)
    {
        for (var i = 0; i < 200 && !task.IsCompleted; i++)
        {
            _factory.Clock.Advance(TimeSpan.FromSeconds(2));
            await Task.Delay(15);
        }

        await task;
    }

    private static async Task<bool> Wrap(Task task)
    {
        try
        {
            await task;
            return true;
        }
        catch (SourceBudgetExceededException)
        {
            return false;
        }
    }

    private sealed record SearchStartedDto(Guid SearchId);
    private sealed record SearchPageDto(int Progress, bool Completed, List<OfferPublicDto> Offers, string? Cursor);
    private sealed record OfferPublicDto(Guid OfferId, Guid HotelId, string HotelName, DateOnly DepartureDate, int Nights,
        string RoomName, string Meal, bool FlightIncluded, decimal PriceRub, string Availability, bool InstantConfirm);
    private sealed record OfferStaffDto(string SourceOfferRef);
    private sealed record DictionaryItemDto(Guid Id, string Name, Guid? ParentId);
}
