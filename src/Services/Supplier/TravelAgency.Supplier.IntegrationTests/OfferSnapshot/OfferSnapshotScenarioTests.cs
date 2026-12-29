using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Contracts.Grpc.Supplier;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.IntegrationTests.OfferSnapshot;

public sealed class OfferSnapshotScenarioTests : IClassFixture<OfferSnapshotScenarioFactory>
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly OfferSnapshotScenarioFactory _factory;

    public OfferSnapshotScenarioTests(OfferSnapshotScenarioFactory factory) => _factory = factory;

    [Fact]
    public async Task GetOfferSnapshot_WithActualize_ReturnsFullSnapshotAndConfirmedPrice()
    {
        var offerId = await SearchOfferAsync();
        _factory.Adapter.ActualizePriceOverride = 91_000;

        var response = await SnapshotAsync(offerId, actualize: true, adults: 2, []);

        response.Status.Should().Be(GetOfferSnapshotResponse.Types.Status.Ok);
        var snapshot = response.Snapshot;
        snapshot.Should().NotBeNull();
        snapshot.SchemaVersion.Should().Be(1);
        snapshot.OfferId.Should().Be(offerId.ToString());
        snapshot.Hotel.Name.Should().Be("Отель TR 1");
        snapshot.Hotel.Country.Should().Be("Турция");
        snapshot.Hotel.Resort.Should().Be("Анталья");
        snapshot.DepartureCity.Should().Be("Москва");
        snapshot.DepartureDate.Should().Be(_factory.Today.AddDays(14).ToString("yyyy-MM-dd"));
        snapshot.ReturnDate.Should().Be(_factory.Today.AddDays(21).ToString("yyyy-MM-dd"));
        snapshot.Nights.Should().Be(7);
        snapshot.Adults.Should().Be(2);
        snapshot.RoomName.Should().Be("Стандарт");
        snapshot.MealCode.Should().Be("AI");
        snapshot.MealName.Should().NotBeNullOrWhiteSpace();
        snapshot.FlightIncluded.Should().BeTrue();
        snapshot.Flights.Should().ContainSingle(f => f.Number == "SU123");
        snapshot.PriceRub.Should().Be("91000");
        snapshot.Surcharges.Should().ContainSingle(s => s.Name == "Топливный сбор" && s.AmountRub == "1500");
        snapshot.PriceConfirmed.Should().BeTrue();
        snapshot.ActualizedAt.Should().NotBeNullOrWhiteSpace();
        snapshot.HotelAvailability.Should().Be("available");
        snapshot.FlightAvailability.Should().Be("available");
        snapshot.Staff.SourceCode.Should().NotBeNullOrWhiteSpace();
        snapshot.Staff.OperatorName.Should().NotBeNullOrWhiteSpace();
        snapshot.Staff.SourceOfferRef.Should().NotBeNullOrWhiteSpace();
        snapshot.PriceRub.Should().NotContain(".");
    }

    [Fact]
    public async Task GetOfferSnapshot_WhenActualizeFlightDiffersFromHotel_KeepsFlightAvailability()
    {
        var offerId = await SearchOfferAsync();
        _factory.Adapter.ActualizeHotelAvailability = Availability.Available;
        _factory.Adapter.ActualizeFlightThere = Availability.OnRequest;
        _factory.Adapter.ActualizeFlightBack = Availability.Available;

        var response = await SnapshotAsync(offerId, actualize: true, adults: 2, []);

        response.Status.Should().Be(GetOfferSnapshotResponse.Types.Status.Ok);
        response.Snapshot.HotelAvailability.Should().Be("available");
        response.Snapshot.FlightAvailability.Should().Be("on_request");
        response.Snapshot.PriceConfirmed.Should().BeTrue();
    }

    [Fact]
    public async Task GetOfferSnapshot_WhenIncludedFlightUnavailable_NeverConfirmsPrice()
    {
        var offerId = await SearchOfferAsync();
        _factory.Adapter.ActualizeFlightBack = Availability.None;

        var response = await SnapshotAsync(offerId, actualize: true, adults: 2, []);

        response.Status.Should().Be(GetOfferSnapshotResponse.Types.Status.NotAvailable);
        response.Snapshot.FlightAvailability.Should().Be("none");
        response.Snapshot.PriceConfirmed.Should().BeFalse();
    }

    [Fact]
    public async Task GetOfferSnapshot_WhenActualizeSaveFails_KeepsSearchPriceUnconfirmed()
    {
        var offerId = await SearchOfferAsync();
        var searchPrice = await SearchPriceAsync(offerId);
        _factory.Adapter.ActualizePriceOverride = 91_000;
        _factory.FailNextSave = true;

        var response = await SnapshotAsync(offerId, actualize: true, adults: 2, []);

        response.Status.Should().Be(GetOfferSnapshotResponse.Types.Status.Ok);
        response.Snapshot.PriceConfirmed.Should().BeFalse();
        response.Snapshot.ActualizedAt.Should().BeEmpty();
        decimal.Parse(response.Snapshot.PriceRub, System.Globalization.CultureInfo.InvariantCulture)
            .Should().Be(decimal.Parse(searchPrice, System.Globalization.CultureInfo.InvariantCulture));
        decimal.Parse(response.Snapshot.PriceRub, System.Globalization.CultureInfo.InvariantCulture)
            .Should().NotBe(91_000);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var stored = await db.SearchOffers.AsNoTracking().SingleAsync(o => o.OfferId == offerId);
        stored.PriceRub.ToString(System.Globalization.CultureInfo.InvariantCulture).Should().Be(searchPrice);
        stored.ActualizedJson.Should().BeNullOrEmpty();
    }

    [Fact]
    public async Task GetOfferSnapshot_RepeatWithin10Minutes_UsesCacheAndDoesNotSpendBudget()
    {
        var offerId = await SearchOfferAsync();
        var first = await SnapshotAsync(offerId, actualize: true, adults: 2, []);
        first.Status.Should().Be(GetOfferSnapshotResponse.Types.Status.Ok);
        var calls = _factory.Adapter.ActualizeCalls;
        var budget = await ActualizationUsedAsync();

        var second = await SnapshotAsync(offerId, actualize: true, adults: 2, []);

        second.Snapshot.PriceRub.Should().Be(first.Snapshot.PriceRub);
        second.Snapshot.PriceConfirmed.Should().BeTrue();
        _factory.Adapter.ActualizeCalls.Should().Be(calls);
        (await ActualizationUsedAsync()).Should().Be(budget);
    }

    [Fact]
    public async Task GetOfferSnapshot_WhenActualizeFails_ReturnsSearchPriceUnconfirmed()
    {
        var offerId = await SearchOfferAsync();
        var searchPrice = await SearchPriceAsync(offerId);
        _factory.Adapter.ActualizeFails = true;

        var response = await SnapshotAsync(offerId, actualize: true, adults: 2, []);

        response.Status.Should().Be(GetOfferSnapshotResponse.Types.Status.Ok);
        response.Snapshot.PriceConfirmed.Should().BeFalse();
        decimal.Parse(response.Snapshot.PriceRub, System.Globalization.CultureInfo.InvariantCulture)
            .Should().Be(decimal.Parse(searchPrice, System.Globalization.CultureInfo.InvariantCulture));
        decimal.Parse(response.Snapshot.PriceRub, System.Globalization.CultureInfo.InvariantCulture)
            .Should().NotBe(1);
    }

    [Fact]
    public async Task GetOfferSnapshot_WhenSourceReportsUnavailable_NeverConfirmsPrice()
    {
        var offerId = await SearchOfferAsync();
        _factory.Adapter.ActualizeNotAvailable = true;

        var response = await SnapshotAsync(offerId, actualize: true, adults: 2, []);

        response.Snapshot.PriceConfirmed.Should().BeFalse();
        response.Status.Should().BeOneOf(
            GetOfferSnapshotResponse.Types.Status.Ok,
            GetOfferSnapshotResponse.Types.Status.NotAvailable);
    }

    [Fact]
    public async Task GetOfferSnapshot_UnknownMeal_NormalizesToOther()
    {
        var offerId = await SearchOfferAsync();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var offer = await db.SearchOffers.SingleAsync(o => o.OfferId == offerId);
            var rewritten = JsonSerializer.Deserialize<OfferPublicRewrite>(offer.PublicJson, Json)! with { Meal = "XXL-UNKNOWN-MEAL-CODE" };
            offer.PublicJson = JsonSerializer.Serialize(rewritten, Json);
            await db.SaveChangesAsync();
        }

        var response = await SnapshotAsync(offerId, actualize: false, adults: 2, []);

        response.Snapshot.MealCode.Should().Be(MealCodes.Other);
        response.Snapshot.MealName.Should().Be("другое");
        response.Snapshot.MealCode.Length.Should().BeLessThanOrEqualTo(16);
    }

    [Fact]
    public async Task GetOfferSnapshot_ExpiredSession_ReturnsExpired()
    {
        var offerId = await SearchOfferAsync();
        _factory.Clock.Advance(TimeSpan.FromMinutes(15));

        var response = await SnapshotAsync(offerId, actualize: true, adults: 2, []);

        response.Status.Should().BeOneOf(
            GetOfferSnapshotResponse.Types.Status.Expired,
            GetOfferSnapshotResponse.Types.Status.NotFound);
    }

    [Fact]
    public async Task GetOfferSnapshot_DifferentParty_IsRejectedWithoutActualizing()
    {
        var offerId = await SearchOfferAsync();
        var calls = _factory.Adapter.ActualizeCalls;

        var otherAdults = await Assert.ThrowsAsync<RpcException>(() => SnapshotAsync(offerId, actualize: true, adults: 3, []));
        otherAdults.StatusCode.Should().Be(StatusCode.InvalidArgument);
        var withChild = await Assert.ThrowsAsync<RpcException>(() => SnapshotAsync(offerId, actualize: true, adults: 2, [5]));
        withChild.StatusCode.Should().Be(StatusCode.InvalidArgument);
        _factory.Adapter.ActualizeCalls.Should().Be(calls);

        var matching = await SnapshotAsync(offerId, actualize: true, adults: 2, []);
        matching.Snapshot.Adults.Should().Be(2);
        _factory.Clock.Advance(TimeSpan.FromMinutes(2));
        var cached = await SnapshotAsync(offerId, actualize: true, adults: 0, []);
        cached.Snapshot.Adults.Should().Be(2);
        cached.Snapshot.ActualizedAt.Should().Be(matching.Snapshot.ActualizedAt);
    }

    [Fact]
    public async Task GetOfferSnapshot_WhenUserLimitExceeded_ReturnsUnconfirmedSearchData()
    {
        var offerId = await SearchOfferAsync();
        var userId = Guid.NewGuid();
        var limiter = _factory.Services.GetRequiredService<TravelAgency.Supplier.Infrastructure.Search.ActualizeRateLimiter>();
        using var channel = GrpcChannel.ForAddress(_factory.GrpcAddress);
        var client = new SupplierService.SupplierServiceClient(channel);
        var request = new GetOfferSnapshotRequest { OfferId = offerId.ToString(), Actualize = true, UserId = userId.ToString() };
        var calls = _factory.Adapter.ActualizeCalls;
        while (limiter.TryAcquire(userId, 10)) { }

        var limited = await client.GetOfferSnapshotAsync(request, Auth());

        limited.Status.Should().Be(GetOfferSnapshotResponse.Types.Status.Ok);
        limited.Snapshot.PriceConfirmed.Should().BeFalse();
        limited.Snapshot.ActualizedAt.Should().BeEmpty();
        _factory.Adapter.ActualizeCalls.Should().Be(calls);

        request.UserId = Guid.NewGuid().ToString();
        var other = await client.GetOfferSnapshotAsync(request, Auth());
        other.Snapshot.PriceConfirmed.Should().BeTrue();
        _factory.Adapter.ActualizeCalls.Should().Be(calls + 1);

        request.UserId = userId.ToString();
        var cached = await client.GetOfferSnapshotAsync(request, Auth());
        cached.Snapshot.PriceConfirmed.Should().BeTrue();
        _factory.Adapter.ActualizeCalls.Should().Be(calls + 1);
    }

    [Fact]
    public async Task GetOfferSnapshot_UnknownOffer_ReturnsNotFound()
    {
        await PrepareCatalogAsync();

        var response = await SnapshotAsync(Guid.NewGuid(), actualize: false, adults: 2, []);

        response.Status.Should().Be(GetOfferSnapshotResponse.Types.Status.NotFound);
    }

    [Fact]
    public async Task GetHotelSummaries_ReturnsKnownHotelsInOneBatch_SkipsUnknown_RejectsOver100()
    {
        await PrepareCatalogAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var hotels = await db.Hotels.AsNoTracking().Take(2).ToListAsync();
        hotels.Should().NotBeEmpty();

        using var channel = GrpcChannel.ForAddress(_factory.GrpcAddress);
        var client = new SupplierService.SupplierServiceClient(channel);
        var request = new GetHotelSummariesRequest();
        foreach (var hotel in hotels)
            request.HotelIds.Add(hotel.Id.ToString());
        request.HotelIds.Add(Guid.NewGuid().ToString());

        var response = await client.GetHotelSummariesAsync(request, Auth());
        response.Hotels.Should().HaveCount(hotels.Count);
        response.Hotels.Select(h => h.Name).Should().Contain("Отель TR 1");
        response.Hotels.Should().OnlyContain(h => h.Country == "Турция" && h.Resort == "Анталья");

        var tooMany = new GetHotelSummariesRequest();
        for (var i = 0; i < 101; i++)
            tooMany.HotelIds.Add(Guid.NewGuid().ToString());
        var oversized = await Assert.ThrowsAsync<RpcException>(
            async () => await client.GetHotelSummariesAsync(tooMany, Auth()));
        oversized.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task GrpcMethods_WithoutServiceToken_AreUnauthenticated()
    {
        using var channel = GrpcChannel.ForAddress(_factory.GrpcAddress);
        var client = new SupplierService.SupplierServiceClient(channel);

        var snapshot = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.GetOfferSnapshotAsync(new GetOfferSnapshotRequest { OfferId = Guid.NewGuid().ToString() }));
        snapshot.StatusCode.Should().Be(StatusCode.Unauthenticated);

        var hotels = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.GetHotelSummariesAsync(new GetHotelSummariesRequest()));
        hotels.StatusCode.Should().Be(StatusCode.Unauthenticated);
    }

    private async Task<GetOfferSnapshotResponse> SnapshotAsync(
        Guid offerId, bool actualize, int adults, int[] childAges)
    {
        using var channel = GrpcChannel.ForAddress(_factory.GrpcAddress);
        var client = new SupplierService.SupplierServiceClient(channel);
        var request = new GetOfferSnapshotRequest
        {
            OfferId = offerId.ToString(),
            Actualize = actualize,
            Adults = adults
        };
        request.ChildAges.AddRange(childAges);
        return await client.GetOfferSnapshotAsync(request, Auth());
    }

    private static CallOptions Auth() =>
        new(new Metadata { { "x-internal-auth", OfferSnapshotScenarioFactory.ServiceToken } });

    private async Task<Guid> SearchOfferAsync()
    {
        await PrepareCatalogAsync();
        using var client = _factory.CreateRestClient();
        var started = await client.PostAsJsonAsync("/supply/searches", await QueryAsync());
        started.StatusCode.Should().BeOneOf(HttpStatusCode.Accepted, HttpStatusCode.OK);
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
        var page = await WaitCompletedAsync(client, searchId);
        page.Offers.Should().NotBeEmpty();
        return page.Offers.First(o => o.Nights == 7).OfferId;
    }

    private async Task<string> SearchPriceAsync(Guid offerId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var offer = await db.SearchOffers.AsNoTracking().SingleAsync(o => o.OfferId == offerId);
        return offer.PriceRub.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task PrepareCatalogAsync()
    {
        await _factory.ResetAsync();
        await RunJobAsync(JobKinds.Dictionaries);
        await RunJobAsync(JobKinds.Hotels);
    }

    private async Task<SearchQueryDto> QueryAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var country = await db.Countries.SingleAsync(c => c.Name == "Турция");
        var city = await db.DepartureCities.SingleAsync(c => c.Name == "Москва");
        var today = _factory.Today;
        return new SearchQueryDto(city.Id, country.Id, [], [], today.AddDays(14), today.AddDays(16), 7, 8, 2, [], [], null);
    }

    private async Task RunJobAsync(string jobKind)
    {
        using var admin = _factory.CreateAuthorizedClient(AppRoles.Admin);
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
        return page;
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

    private sealed record SearchQueryDto(
        Guid DepartureCityId, Guid CountryId, Guid[] ResortIds, Guid[] HotelIds,
        DateOnly DateFrom, DateOnly DateTo, int NightsFrom, int NightsTo,
        int Adults, int[] ChildAges, Guid[] Meals, int? StarsFrom);

    private sealed record SearchStartedDto(Guid SearchId);
    private sealed record SearchPageDto(int Progress, bool Completed, List<OfferPublicDto> Offers, string? Cursor);
    private sealed record OfferPublicDto(Guid OfferId, int Nights, decimal PriceRub);

    private sealed record OfferPublicRewrite(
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
}
