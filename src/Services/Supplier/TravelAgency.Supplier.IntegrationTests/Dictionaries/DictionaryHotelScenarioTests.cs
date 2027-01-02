using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Application.Dictionaries;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.IntegrationTests.Dictionaries;

public sealed class DictionaryHotelScenarioTests : IClassFixture<DictionaryHotelApiFactory>
{
    private readonly DictionaryHotelApiFactory _factory;

    public DictionaryHotelScenarioTests(DictionaryHotelApiFactory factory) => _factory = factory;

    [Fact]
    public async Task RepeatedLoad_CreatesNoDuplicates()
    {
        await _factory.ResetCatalogAsync();
        await LoadDictionariesAndHotelsAsync();
        var first = await CountsAsync();

        await LoadDictionariesAndHotelsAsync();
        var second = await CountsAsync();

        second.Countries.Should().Be(first.Countries);
        second.Resorts.Should().Be(first.Resorts);
        second.Cities.Should().Be(first.Cities);
        second.Hotels.Should().Be(first.Hotels);
        second.HotelMaps.Should().Be(first.HotelMaps);
        second.DictMaps.Should().Be(first.DictMaps);
        first.Hotels.Should().BeGreaterThan(0);
        first.Countries.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task ConfidentMatch_Merges_DisputedGoesPending_WeakCreatesNewHotel()
    {
        await _factory.ResetCatalogAsync();
        await LoadDictionariesAndHotelsAsync();

        Guid countryId;
        Guid resortId;
        Guid confidentHotelId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var country = await db.Countries.SingleAsync(c => c.Name == "Турция");
            var resort = await db.Resorts.SingleAsync(r => r.Name == "Анталья" && r.CountryId == country.Id);
            countryId = country.Id;
            resortId = resort.Id;
            confidentHotelId = Guid.NewGuid();
            db.Hotels.Add(new Domain.Entities.Hotel
            {
                Id = confidentHotelId,
                Name = "Rixos Premium",
                NormalizedName = "rixos premium",
                CountryId = countryId,
                ResortId = resortId,
                Stars = 5,
                Latitude = 36.8500,
                Longitude = 30.7500
            });
            db.Hotels.Add(new Domain.Entities.Hotel
            {
                Id = Guid.NewGuid(),
                Name = "Side Garden Resort",
                NormalizedName = "side garden",
                CountryId = countryId,
                ResortId = resortId,
                Stars = 4,
                Latitude = 36.1000,
                Longitude = 30.1000
            });
            await db.SaveChangesAsync();
        }

        _factory.Adapter.Hotels =
        [
            new("HX1", "Hotel Rixos Premium 5*", "TR", "TR1", 5, 36.8501, 30.7501),
            new("HX2", "Side Garden", "TR", "TR1", 4, null, null),
            new("HX3", "Completely Different Lodge", "TR", "TR1", 3, 37.5, 31.5)
        ];

        await RunJobAsync(JobKinds.Hotels);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var confident = await db.HotelMappings.SingleAsync(m => m.SourceHotelCode == "HX1");
            confident.State.Should().Be(MappingStates.Auto);
            confident.HotelId.Should().Be(confidentHotelId);

            var disputed = await db.HotelMappings.SingleAsync(m => m.SourceHotelCode == "HX2");
            disputed.State.Should().Be(MappingStates.Pending);
            disputed.HotelId.Should().NotBeNull();
            disputed.CandidateHotelId.Should().NotBeNull();
            disputed.HotelId.Should().NotBe(disputed.CandidateHotelId!.Value);

            var weak = await db.HotelMappings.SingleAsync(m => m.SourceHotelCode == "HX3");
            weak.State.Should().Be(MappingStates.Auto);
            weak.HotelId.Should().NotBeNull();
            (await db.Hotels.CountAsync(h => h.Id == weak.HotelId)).Should().Be(1);
        }

        await RunJobAsync(JobKinds.Hotels);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var disputed = await db.HotelMappings.SingleAsync(m => m.SourceHotelCode == "HX2");
            disputed.State.Should().Be(MappingStates.Pending);
        }
    }

    [Fact]
    public async Task AdminConfirmAndReject_ChangeMapping()
    {
        await _factory.ResetCatalogAsync();
        await LoadDictionariesAndHotelsAsync();

        Guid pendingId;
        Guid candidateId;
        Guid pendingHotelId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var country = await db.Countries.SingleAsync(c => c.Name == "Турция");
            var resort = await db.Resorts.SingleAsync(r => r.Name == "Анталья");
            candidateId = Guid.NewGuid();
            db.Hotels.Add(new Domain.Entities.Hotel
            {
                Id = candidateId,
                Name = "Side Garden Resort",
                NormalizedName = "side garden",
                CountryId = country.Id,
                ResortId = resort.Id,
                Stars = 4
            });
            await db.SaveChangesAsync();
        }

        _factory.Adapter.Hotels =
        [
            new("HX2", "Side Garden", "TR", "TR1", 4, null, null),
            new("HX4", "Side Garden Spa", "TR", "TR1", 4, null, null)
        ];
        await RunJobAsync(JobKinds.Hotels);

        using var admin = Client(AppRoles.Admin);
        var pending = await admin.GetFromJsonAsync<List<MappingAdminDto>>("/supply/admin/mappings?state=pending&kind=hotel");
        pending.Should().NotBeNull();
        pending!.Should().HaveCountGreaterThanOrEqualTo(2);
        var confirmRow = pending.Single(m => m.SourceCode == "HX2");
        var rejectRow = pending.Single(m => m.SourceCode == "HX4");
        pendingId = confirmRow.Id;
        pendingHotelId = rejectRow.HotelId!.Value;

        var confirmed = await admin.PostAsJsonAsync($"/supply/admin/mappings/{pendingId}/confirm", new ConfirmMappingRequest(candidateId));
        confirmed.StatusCode.Should().Be(HttpStatusCode.OK);

        var rejected = await admin.PostAsJsonAsync($"/supply/admin/mappings/{rejectRow.Id}/reject", new { });
        rejected.StatusCode.Should().Be(HttpStatusCode.OK);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var confirmedMap = await db.HotelMappings.SingleAsync(m => m.Id == pendingId);
            confirmedMap.State.Should().Be(MappingStates.Confirmed);
            confirmedMap.HotelId.Should().Be(candidateId);

            var rejectedMap = await db.HotelMappings.SingleAsync(m => m.Id == rejectRow.Id);
            rejectedMap.State.Should().Be(MappingStates.Rejected);
            rejectedMap.HotelId.Should().Be(pendingHotelId);
        }
    }

    [Fact]
    public async Task Dictionaries_ArePublic_MappingsAreAdminOnly()
    {
        await _factory.ResetCatalogAsync();
        await LoadDictionariesAndHotelsAsync();

        using var anonymous = _factory.CreateClient();
        var countries = await anonymous.GetFromJsonAsync<List<DictionaryItemDto>>("/supply/dictionaries/countries");
        countries.Should().NotBeNull();
        countries!.Should().Contain(c => c.Name == "Турция");

        var resorts = await anonymous.GetFromJsonAsync<List<DictionaryItemDto>>("/supply/dictionaries/resorts");
        resorts.Should().Contain(r => r.Name == "Анталья" && r.ParentId != null);

        var cities = await anonymous.GetFromJsonAsync<List<DictionaryItemDto>>("/supply/dictionaries/departure-cities");
        cities.Should().Contain(c => c.Name == "Москва");

        var meals = await anonymous.GetFromJsonAsync<List<DictionaryItemDto>>("/supply/dictionaries/meals");
        meals.Should().Contain(m => m.Name == "другое");

        (await anonymous.GetAsync("/supply/admin/mappings")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var manager = Client(AppRoles.Manager);
        (await manager.GetAsync("/supply/admin/mappings")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var client = Client(AppRoles.Client);
        (await client.GetAsync("/supply/admin/mappings")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var admin = Client(AppRoles.Admin);
        (await admin.GetAsync("/supply/admin/mappings?state=pending&kind=hotel")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ParallelDictionariesAndHotels_FillWithoutDuplicatesOrFailedRuns()
    {
        await _factory.ResetCatalogAsync();
        using var admin = Client(AppRoles.Admin);
        var dictionaries = await admin.PostAsJsonAsync($"/supply/admin/sources/{_factory.SourceId}/runs", new StartRunRequest(JobKinds.Dictionaries));
        var hotels = await admin.PostAsJsonAsync($"/supply/admin/sources/{_factory.SourceId}/runs", new StartRunRequest(JobKinds.Hotels));
        dictionaries.StatusCode.Should().Be(HttpStatusCode.OK);
        hotels.StatusCode.Should().Be(HttpStatusCode.OK);
        var dictRun = await dictionaries.Content.ReadFromJsonAsync<StartRunResponse>();
        var hotelRun = await hotels.Content.ReadFromJsonAsync<StartRunResponse>();

        await WaitSucceededAsync(admin, dictRun!.RunId);
        await WaitSucceededAsync(admin, hotelRun!.RunId);

        var counts = await CountsAsync();
        counts.Countries.Should().Be(2);
        counts.Hotels.Should().Be(2);
        counts.HotelMaps.Should().Be(2);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        (await db.Countries.Select(c => c.Name).Distinct().CountAsync()).Should().Be(counts.Countries);
    }

    [Fact]
    public async Task PendingPlaceholder_IsNotUsedAsLaterMatchCandidate()
    {
        await _factory.ResetCatalogAsync();
        await LoadDictionariesAndHotelsAsync();

        Guid candidateId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var country = await db.Countries.SingleAsync(c => c.Name == "Турция");
            var resort = await db.Resorts.SingleAsync(r => r.Name == "Анталья");
            candidateId = Guid.NewGuid();
            db.Hotels.Add(new Domain.Entities.Hotel
            {
                Id = candidateId,
                Name = "Side Garden Resort",
                NormalizedName = "side garden",
                CountryId = country.Id,
                ResortId = resort.Id,
                Stars = 4
            });
            await db.SaveChangesAsync();
        }

        _factory.Adapter.Hotels = [new("HX2", "Side Garden", "TR", "TR1", 4, null, null)];
        await RunJobAsync(JobKinds.Hotels);

        Guid placeholderId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var pending = await db.HotelMappings.SingleAsync(m => m.SourceHotelCode == "HX2");
            pending.State.Should().Be(MappingStates.Pending);
            placeholderId = pending.HotelId!.Value;
        }

        _factory.Adapter.Hotels =
        [
            new("HX2", "Side Garden", "TR", "TR1", 4, null, null),
            new("HX5", "Side Garden", "TR", "TR1", 4, null, null)
        ];
        await RunJobAsync(JobKinds.Hotels);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var later = await db.HotelMappings.SingleAsync(m => m.SourceHotelCode == "HX5");
            later.HotelId.Should().NotBe(placeholderId);
            later.CandidateHotelId.Should().NotBe(placeholderId);
        }
    }

    [Fact]
    public async Task PagedHotelLoad_MatchesAcrossPages_AndCreatesNoDuplicates()
    {
        await _factory.ResetCatalogAsync();
        await RunJobAsync(JobKinds.Dictionaries);

        Guid confidentHotelId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var country = await db.Countries.SingleAsync(c => c.Name == "Турция");
            var resort = await db.Resorts.SingleAsync(r => r.Name == "Анталья" && r.CountryId == country.Id);
            confidentHotelId = Guid.NewGuid();
            db.Hotels.Add(new Domain.Entities.Hotel
            {
                Id = confidentHotelId,
                Name = "Rixos Premium",
                NormalizedName = "rixos premium",
                CountryId = country.Id,
                ResortId = resort.Id,
                Stars = 5,
                Latitude = 36.8500,
                Longitude = 30.7500
            });
            await db.SaveChangesAsync();
        }

        _factory.Adapter.HotelPageSize = 1;
        _factory.Adapter.Hotels =
        [
            new("HX1", "Hotel Rixos Premium 5*", "TR", "TR1", 5, 36.8501, 30.7501),
            new("HX3", "Completely Different Lodge", "TR", "TR1", 3, 37.5, 31.5),
            new("HX6", "Hotel Rixos Premium 5*", "TR", "TR1", 5, 36.8501, 30.7501)
        ];

        await RunJobAsync(JobKinds.Hotels);
        var first = await CountsAsync();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var confident = await db.HotelMappings.SingleAsync(m => m.SourceHotelCode == "HX1");
            confident.State.Should().Be(MappingStates.Auto);
            confident.HotelId.Should().Be(confidentHotelId);

            var later = await db.HotelMappings.SingleAsync(m => m.SourceHotelCode == "HX6");
            later.State.Should().Be(MappingStates.Auto);
            later.HotelId.Should().Be(confidentHotelId);

            var weak = await db.HotelMappings.SingleAsync(m => m.SourceHotelCode == "HX3");
            weak.State.Should().Be(MappingStates.Auto);
            weak.HotelId.Should().NotBe(confidentHotelId);
        }

        await RunJobAsync(JobKinds.Hotels);
        var second = await CountsAsync();
        second.Hotels.Should().Be(first.Hotels);
        second.HotelMaps.Should().Be(first.HotelMaps);
        first.HotelMaps.Should().Be(3);
    }

    [Fact]
    public async Task RepeatedHotelLoad_PreservesSourceDetails()
    {
        await _factory.ResetCatalogAsync();
        await LoadDictionariesAndHotelsAsync();

        Guid mappingId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var mapping = await db.HotelMappings.SingleAsync(m => m.SourceHotelCode == "H001");
            mappingId = mapping.Id;
            mapping.Description = "Описание источника";
            mapping.DetailsLatitude = 36.81;
            mapping.DetailsLongitude = 30.71;
            mapping.RoomTypes = """[{"code":"STD","name":"Стандарт"}]""";
            db.HotelMappingPhotos.Add(new Domain.Entities.HotelMappingPhoto
            {
                Id = Guid.NewGuid(),
                HotelMappingId = mapping.Id,
                SourceUrl = "https://src.example/h001.jpg",
                Position = 0
            });
            await db.SaveChangesAsync();
        }

        await RunJobAsync(JobKinds.Hotels);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var mapping = await db.HotelMappings.SingleAsync(m => m.Id == mappingId);
            mapping.Description.Should().Be("Описание источника");
            mapping.DetailsLatitude.Should().Be(36.81);
            mapping.DetailsLongitude.Should().Be(30.71);
            mapping.RoomTypes.Should().Contain("STD");
            var photo = await db.HotelMappingPhotos.SingleAsync(p => p.HotelMappingId == mappingId);
            photo.SourceUrl.Should().Be("https://src.example/h001.jpg");
        }
    }

    [Fact]
    public async Task CaseVariantCountryName_ReusesExistingCountry()
    {
        await _factory.ResetCatalogAsync();
        await RunJobAsync(JobKinds.Dictionaries);

        _factory.Adapter.Countries =
        [
            new("TR", "турция", null, new Dictionary<string, string>()),
            new("EG", "египет", null, new Dictionary<string, string>())
        ];
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            db.SourceDictionaryMaps.RemoveRange(db.SourceDictionaryMaps.Where(m => m.Kind == DictionaryMapKinds.Country));
            await db.SaveChangesAsync();
        }

        await RunJobAsync(JobKinds.Dictionaries);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            (await db.Countries.CountAsync()).Should().Be(2);
        }
    }

    [Fact]
    public async Task UnknownMeal_GoesToQueue_AndShowsAsOther()
    {
        await _factory.ResetCatalogAsync();
        _factory.Adapter.Meals =
        [
            new("RO", "Без питания", null, new Dictionary<string, string>()),
            new("XX", "Неизвестное питание", null, new Dictionary<string, string>())
        ];
        await RunJobAsync(JobKinds.Dictionaries);

        using var anonymous = _factory.CreateClient();
        var meals = await anonymous.GetFromJsonAsync<List<DictionaryItemDto>>("/supply/dictionaries/meals");
        meals.Should().Contain(m => m.Name == "другое");

        using var admin = Client(AppRoles.Admin);
        var pending = await admin.GetFromJsonAsync<List<MappingAdminDto>>("/supply/admin/mappings?state=pending&kind=meal");
        pending.Should().Contain(m => m.SourceCode == "XX" && m.State == MappingStates.Pending);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var map = await db.SourceDictionaryMaps.SingleAsync(m => m.Kind == DictionaryMapKinds.Meal && m.SourceCode == "XX");
        var other = await db.MealTypes.SingleAsync(m => m.Code == MealCodes.Other);
        map.TargetId.Should().Be(other.Id);
        map.State.Should().Be(MappingStates.Pending);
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

    private async Task WaitSucceededAsync(HttpClient admin, Guid runId)
    {
        SourceRunDto? finished = null;
        for (var i = 0; i < 240; i++)
        {
            var journal = await admin.GetFromJsonAsync<SourceRunListDto>($"/supply/admin/runs?sourceId={_factory.SourceId}&pageSize=50");
            finished = journal?.Items.FirstOrDefault(r => r.Id == runId && r.Status != "running");
            if (finished is not null)
                break;
            await Task.Delay(50);
        }

        finished.Should().NotBeNull();
        finished!.Status.Should().Be("succeeded", finished.ErrorMessage);
    }

    private async Task<(int Countries, int Resorts, int Cities, int Hotels, int HotelMaps, int DictMaps)> CountsAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return (
            await db.Countries.CountAsync(),
            await db.Resorts.CountAsync(),
            await db.DepartureCities.CountAsync(),
            await db.Hotels.CountAsync(),
            await db.HotelMappings.CountAsync(),
            await db.SourceDictionaryMaps.CountAsync());
    }

    private HttpClient Client(string role)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(Guid.NewGuid(), role));
        return client;
    }
}
