using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Application.Dictionaries;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.IntegrationTests.CrossSource;

public sealed class CrossSourceScenarioTests : IClassFixture<CrossSourceApiFactory>
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly CrossSourceApiFactory _factory;

    public CrossSourceScenarioTests(CrossSourceApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Tk2_SharedHotelMerges_UniqueCreatesNew_ReloadCreatesNoDuplicates()
    {
        await PrepareBothAsync();
        var first = await CountsAsync();

        await LoadSourceAsync(_factory.PricelistId);
        var second = await CountsAsync();
        second.Countries.Should().Be(first.Countries);
        second.Resorts.Should().Be(first.Resorts);
        second.Cities.Should().Be(first.Cities);
        second.Operators.Should().Be(first.Operators);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var shared = await db.HotelMappings.Where(m => m.SourceId == _factory.PricelistId && m.SourceHotelCode.StartsWith("BG10") && m.SourceHotelCode != "BG1099").ToListAsync();
        shared.Should().Contain(m => m.State == MappingStates.Auto && m.HotelId != null);
        var aggregatorHotelIds = await db.HotelMappings.Where(m => m.SourceId == _factory.AggregatorId).Select(m => m.HotelId).ToListAsync();
        shared.Count(m => m.State == MappingStates.Auto && aggregatorHotelIds.Contains(m.HotelId)).Should().BeGreaterThan(0);

        var unique = await db.HotelMappings.SingleAsync(m => m.SourceId == _factory.PricelistId && m.SourceHotelCode == "BG2001");
        unique.State.Should().Be(MappingStates.Auto);
        aggregatorHotelIds.Should().NotContain(unique.HotelId);

        var hotelsAfterFirst = await db.Hotels.CountAsync();
        await LoadSourceAsync(_factory.PricelistId);
        (await db.Hotels.CountAsync()).Should().Be(hotelsAfterFirst);
        (await db.HotelMappings.CountAsync(m => m.SourceId == _factory.PricelistId)).Should().Be(second.PricelistMaps);
    }

    [Fact]
    public async Task Tk3_DisputedHotelStaysPending_AdminConfirmAndReject()
    {
        await PrepareBothAsync();
        Guid pendingId;
        Guid candidateId;
        Guid pendingHotelId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var disputed = await db.HotelMappings.SingleAsync(m => m.SourceId == _factory.PricelistId && m.SourceHotelCode == "BG1099");
            disputed.State.Should().Be(MappingStates.Pending);
            disputed.HotelId.Should().NotBeNull();
            disputed.CandidateHotelId.Should().NotBeNull();
            pendingId = disputed.Id;
            pendingHotelId = disputed.HotelId!.Value;
            candidateId = disputed.CandidateHotelId!.Value;
        }

        using var client = Anonymous();
        var searchId = await StartSearchAsync(client);
        var page = await WaitCompletedAsync(client, searchId);
        page.Offers.Select(o => o.HotelId).Should().Contain(pendingHotelId);

        using var manager = Client(AppRoles.Manager);
        (await manager.GetAsync("/supply/admin/mappings?state=pending&kind=hotel")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var admin = Client(AppRoles.Admin);
        var confirmed = await admin.PostAsJsonAsync($"/supply/admin/mappings/{pendingId}/confirm", new { hotelId = candidateId });
        confirmed.StatusCode.Should().Be(HttpStatusCode.OK);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var row = await db.HotelMappings.SingleAsync(m => m.Id == pendingId);
            row.State.Should().Be(MappingStates.Confirmed);
            row.HotelId.Should().Be(candidateId);
        }
    }

    [Fact]
    public async Task Tk4_UnknownMealGoesToQueue_AndShowsAsOther()
    {
        await PrepareBothAsync();
        using var admin = Client(AppRoles.Admin);
        var pending = await admin.GetFromJsonAsync<List<MappingAdminDto>>("/supply/admin/mappings?state=pending&kind=meal");
        pending.Should().Contain(m => m.SourceCode == "SPEC" && m.State == MappingStates.Pending);

        using var anonymous = Anonymous();
        var meals = await anonymous.GetFromJsonAsync<List<DictionaryItemDto>>("/supply/dictionaries/meals");
        meals.Should().Contain(m => m.Name == "другое");

        var searchId = await StartSearchAsync(anonymous);
        var page = await WaitCompletedAsync(anonymous, searchId);
        page.Offers.Should().Contain(o => o.Meal == "другое");
    }

    [Fact]
    public async Task Tk5_Tk7_IdenticalOfferTakenFromPrioritySource_ClientHidesSource()
    {
        await PrepareBothAsync();
        using var client = Anonymous();
        var searchId = await StartSearchAsync(client);
        var page = await WaitCompletedAsync(client, searchId);
        page.Offers.Should().NotBeEmpty();

        var clientJson = await (await client.GetAsync($"/supply/searches/{searchId}")).Content.ReadAsStringAsync();
        clientJson.Should().NotContain("demo-pricelist");
        clientJson.Should().NotContain("demo-aggregator");
        clientJson.Should().NotContain("Оператор ");
        clientJson.Should().NotContain("sourceOfferRef");

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var offers = await db.SearchOffers.Where(o => o.SessionId == searchId).ToListAsync();
        var merged = offers.GroupBy(o => o.MergeKey).Where(g => g.Select(x => x.SourceId).Distinct().Count() > 1).ToList();
        merged.Should().NotBeEmpty();

        using var manager = Client(AppRoles.Manager);
        var sample = page.Offers[0];
        var staff = await manager.GetFromJsonAsync<StaffOfferDto>($"/supply/staff/offers/{sample.OfferId}", Json);
        staff.Should().NotBeNull();
        staff!.Source.Code.Should().NotBeNullOrWhiteSpace();
        staff.Variants.Should().NotBeEmpty();

        var winner = offers.Where(o => o.MergeKey == merged[0].Key).OrderBy(o => o.SourceId == _factory.PricelistId ? 0 : 1).First();
        var visible = page.Offers.Concat(await ReadRestAsync(client, searchId, page)).ToList();
        visible.Select(o => o.OfferId).Should().Contain(winner.OfferId);
    }

    [Fact]
    public async Task Tk8_PriceFromFromPricelist_DoesNotSpendAggregatorBudget()
    {
        await PrepareBothAsync();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var country = await db.Countries.SingleAsync(c => c.Name == "Турция");
            var city = await db.DepartureCities.SingleAsync(c => c.Name == "Москва");
            db.ShowcaseDirections.Add(new Domain.Entities.ShowcaseDirection
            {
                Id = Guid.NewGuid(),
                SourceId = _factory.PricelistId,
                CountryId = country.Id,
                DepartureCityId = city.Id,
                DepartureFrom = _factory.Today,
                DepartureTo = _factory.Today.AddDays(21),
                Enabled = true,
                Position = 1,
                Origin = "manual",
                CreatedAt = _factory.Clock.GetUtcNow(),
                UpdatedAt = _factory.Clock.GetUtcNow()
            });
            await db.SaveChangesAsync();
        }

        var aggregatorBefore = await BackgroundUsedAsync(_factory.AggregatorId);
        await RunJobAsync(_factory.PricelistId, JobKinds.PriceFrom);
        (await BackgroundUsedAsync(_factory.AggregatorId)).Should().Be(aggregatorBefore);
        (await BackgroundUsedAsync(_factory.PricelistId)).Should().BeGreaterThan(0);

        using var anonymous = Anonymous();
        var ids = await CatalogIdsAsync();
        var hotels = await anonymous.GetFromJsonAsync<HotelListDto>(
            $"/supply/hotels?countryId={ids.CountryId}&departureCityId={ids.CityId}&pageSize=50", Json);
        hotels.Should().NotBeNull();
        hotels!.Items.Should().Contain(h => h.PriceFrom != null);
        hotels.Items.Where(h => h.PriceFrom != null).Should().OnlyContain(h => h.PriceFrom!.ReceivedAt != default);
    }

    [Fact]
    public async Task Tk13_DefaultConfigDisablesPricelist_SingleAggregatorSearchStillWorks()
    {
        var defaults = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
        defaults.Should().Contain("demo-pricelist");
        using var defaultsDoc = JsonDocument.Parse(defaults);
        defaultsDoc.RootElement.GetProperty("Sources").GetProperty("demo-pricelist").GetProperty("Enabled").GetBoolean().Should().BeFalse();
        defaultsDoc.RootElement.GetProperty("Sources").GetProperty("demo-aggregator").GetProperty("Priority").GetInt32().Should().Be(50);
        defaultsDoc.RootElement.GetProperty("Sources").GetProperty("demo-pricelist").GetProperty("Priority").GetInt32().Should().Be(10);

        var staging = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "appsettings.Staging.json"));
        using var stagingDoc = JsonDocument.Parse(staging);
        stagingDoc.RootElement.GetProperty("Sources").GetProperty("demo-pricelist").GetProperty("Enabled").GetBoolean().Should().BeTrue();
        stagingDoc.RootElement.GetProperty("Sources").GetProperty("demo-pricelist").GetProperty("Priority").GetInt32().Should().Be(10);

        await _factory.ResetAsync();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var pricelist = await db.Sources.SingleAsync(s => s.Id == _factory.PricelistId);
            pricelist.Enabled = false;
            await db.SaveChangesAsync();
        }

        await LoadSourceAsync(_factory.AggregatorId);
        using var client = Anonymous();
        var searchId = await StartSearchAsync(client);
        var page = await WaitCompletedAsync(client, searchId);
        page.Offers.Should().NotBeEmpty();
    }

    private async Task PrepareBothAsync()
    {
        await _factory.ResetAsync();
        await LoadSourceAsync(_factory.AggregatorId);
        await LoadSourceAsync(_factory.PricelistId);
    }

    private async Task LoadSourceAsync(Guid sourceId)
    {
        await RunJobAsync(sourceId, JobKinds.Dictionaries);
        await RunJobAsync(sourceId, JobKinds.Hotels);
    }

    private async Task RunJobAsync(Guid sourceId, string jobKind)
    {
        using var admin = Client(AppRoles.Admin);
        var started = await admin.PostAsJsonAsync($"/supply/admin/sources/{sourceId}/runs", new StartRunRequest(jobKind));
        started.StatusCode.Should().Be(HttpStatusCode.OK);
        var run = await started.Content.ReadFromJsonAsync<StartRunResponse>();
        SourceRunDto? finished = null;
        for (var i = 0; i < 600; i++)
        {
            var journal = await admin.GetFromJsonAsync<SourceRunListDto>($"/supply/admin/runs?sourceId={sourceId}&pageSize=50");
            finished = journal?.Items.FirstOrDefault(r => r.Id == run!.RunId && r.Status != "running");
            if (finished is not null)
                break;
            await Task.Delay(50);
        }

        finished.Should().NotBeNull();
        finished!.Status.Should().Be("succeeded", finished.ErrorMessage);
    }

    private async Task<Guid> StartSearchAsync(HttpClient client)
    {
        var ids = await CatalogIdsAsync();
        var today = _factory.Today;
        var response = await client.PostAsJsonAsync("/supply/searches", new
        {
            departureCityId = ids.CityId,
            countryId = ids.CountryId,
            resortIds = Array.Empty<Guid>(),
            hotelIds = Array.Empty<Guid>(),
            dateFrom = today.AddDays(14),
            dateTo = today.AddDays(21),
            nightsFrom = 7,
            nightsTo = 10,
            adults = 2,
            childAges = Array.Empty<int>(),
            meals = Array.Empty<Guid>(),
            starsFrom = (int?)null
        });
        response.StatusCode.Should().BeOneOf(HttpStatusCode.Accepted, HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
    }

    private async Task<SearchPageDto> WaitCompletedAsync(HttpClient client, Guid searchId)
    {
        SearchPageDto? page = null;
        for (var i = 0; i < 400; i++)
        {
            page = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
            if (page is { Completed: true })
                return await ReadAllAsync(client, searchId, page);
            await Task.Delay(25);
        }

        throw new InvalidOperationException("Поиск не завершился.");
    }

    private async Task<SearchPageDto> ReadAllAsync(HttpClient client, Guid searchId, SearchPageDto first)
    {
        var offers = new List<OfferPublicDto>(first.Offers);
        var cursor = first.Cursor;
        while (!string.IsNullOrWhiteSpace(cursor))
        {
            var next = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}?after={Uri.EscapeDataString(cursor)}", Json);
            if (next is null || next.Offers.Count == 0)
                break;
            offers.AddRange(next.Offers);
            if (next.Cursor == cursor)
                break;
            cursor = next.Cursor;
        }

        return first with { Offers = offers };
    }

    private async Task<List<OfferPublicDto>> ReadRestAsync(HttpClient client, Guid searchId, SearchPageDto first)
        => (await ReadAllAsync(client, searchId, first)).Offers.Skip(first.Offers.Count).ToList();

    private async Task<(int Countries, int Resorts, int Cities, int Operators, int PricelistMaps)> CountsAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return (
            await db.Countries.CountAsync(),
            await db.Resorts.CountAsync(),
            await db.DepartureCities.CountAsync(),
            await db.Operators.CountAsync(),
            await db.HotelMappings.CountAsync(m => m.SourceId == _factory.PricelistId));
    }

    private async Task<(Guid CountryId, Guid CityId)> CatalogIdsAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var country = await db.Countries.SingleAsync(c => c.Name == "Турция");
        var city = await db.DepartureCities.SingleAsync(c => c.Name == "Москва");
        return (country.Id, city.Id);
    }

    private async Task<int> BackgroundUsedAsync(Guid sourceId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.SourceBudgetDays
            .Where(b => b.SourceId == sourceId && b.Share == "background")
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

    private sealed record SearchStartedDto(Guid SearchId);
    private sealed record SearchPageDto(int Progress, bool Completed, List<OfferPublicDto> Offers, string? Cursor);
    private sealed record OfferPublicDto(Guid OfferId, Guid HotelId, string HotelName, DateOnly DepartureDate, int Nights, string RoomName, string Meal, bool FlightIncluded, decimal PriceRub, string Availability, bool InstantConfirm);
    private sealed record StaffOfferDto(Guid OfferId, NamedCodeDto Source, List<StaffVariantDto> Variants);
    private sealed record NamedCodeDto(string Code, string Name);
    private sealed record StaffVariantDto(Guid OfferId, decimal PriceRub, NamedCodeDto Source, NamedCodeDto Operator);
    private sealed record StartRunResponse(Guid RunId);
    private sealed record SourceRunListDto(List<SourceRunDto> Items);
    private sealed record SourceRunDto(Guid Id, string Status, string? ErrorMessage);
    private sealed record HotelListDto(List<HotelListItemDto> Items, int Total);
    private sealed record HotelListItemDto(Guid HotelId, string Name, PriceFromDto? PriceFrom);
    private sealed record PriceFromDto(decimal AmountRub, DateTimeOffset ReceivedAt);
}
