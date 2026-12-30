using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Showcase;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.PriceFrom;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.Infrastructure.Showcase;
using TravelAgency.Supplier.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.IntegrationTests.Showcase;

public sealed class ShowcaseScenarioTests : IClassFixture<ShowcaseScenarioApiFactory>
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly ShowcaseScenarioApiFactory _factory;

    public ShowcaseScenarioTests(ShowcaseScenarioApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Tk1_StaffMethods_RejectAnonymousClientAndManagerWithoutRight_AllowShowcaseAndAdmin()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        var created = await CreateAsync(staff, ids, sourceId: _factory.SourceId);
        var suggestionId = await InsertAddSuggestionAsync(ids);
        var calls = StaffCalls(created.Id, suggestionId);

        using var anonymous = Anonymous();
        using var client = Client(AppRoles.Client, ManagerRights.Showcase);
        using var manager = Client(AppRoles.Manager);
        using var showcase = Staff();
        using var admin = Client(AppRoles.Admin);

        foreach (var call in calls)
        {
            (await SendAsync(anonymous, call)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await SendAsync(client, call)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await SendAsync(manager, call)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        (await DirectionCountAsync()).Should().Be(1);
        (await SuggestionStateAsync(suggestionId)).Should().Be("new");

        foreach (var call in calls.Where(c => c.IsRead))
        {
            (await SendAsync(showcase, call)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await SendAsync(admin, call)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using var publicHotels = Anonymous();
        var hotels = await publicHotels.GetAsync($"/supply/hotels?countryId={ids.CountryId}&departureCityId={ids.CityId}");
        hotels.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await hotels.Content.ReadAsStringAsync();
        body.Should().NotContain("scenario");
        body.Should().NotContain("source");
    }

    [Fact]
    public async Task Tk3_CreateWithoutDates_UsesTodayPlusFourteen_ManualOrigin_Appends_NullSourceMeansAll()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();

        var first = await CreateAsync(staff, ids, sourceId: _factory.SourceId);
        first.DepartureFrom.Should().Be(_factory.Today);
        first.DepartureTo.Should().Be(_factory.Today.AddDays(14));
        first.Origin.Should().Be("manual");
        first.SourceId.Should().Be(_factory.SourceId);
        first.Enabled.Should().BeTrue();

        var second = await CreateAsync(staff, ids, sourceId: null, cityId: ids.LedCityId);
        second.SourceId.Should().BeNull();
        second.Origin.Should().Be("manual");
        second.DepartureFrom.Should().Be(_factory.Today);
        second.DepartureTo.Should().Be(_factory.Today.AddDays(14));

        var list = await ListAsync(staff);
        list.Items.Select(i => i.Id).Should().Equal(first.Id, second.Id);
        list.Items[1].Position.Should().BeGreaterThan(list.Items[0].Position);
    }

    [Fact]
    public async Task Tk4_UnknownDictionaryIds_ForeignResort_FreeText_AndLongNote_AreRejected()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        var created = await CreateAsync(staff, ids, sourceId: _factory.SourceId);
        var unknown = Guid.Parse("99999999-9999-4999-8999-999999999999");

        await AssertBadCreate(staff, new { sourceId = unknown, countryId = ids.CountryId, departureCityId = ids.CityId });
        await AssertBadCreate(staff, new { countryId = unknown, departureCityId = ids.CityId });
        await AssertBadCreate(staff, new { countryId = ids.CountryId, departureCityId = unknown });
        await AssertBadCreate(staff, new { countryId = ids.CountryId, departureCityId = ids.CityId, resortId = unknown });
        await AssertBadCreate(staff, new { countryId = ids.CountryId, departureCityId = ids.CityId, resortId = ids.HurghadaId });

        var freeText = await staff.PostAsync("/supply/staff/showcase/directions",
            new StringContent("""{"countryId":"Турция","departureCityId":"Москва"}""", Encoding.UTF8, "application/json"));
        freeText.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var longNote = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", new
        {
            countryId = ids.CountryId,
            departureCityId = ids.CityId,
            note = new string('я', 301)
        });
        longNote.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var note300 = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", new
        {
            countryId = ids.CountryId,
            departureCityId = ids.LedCityId,
            note = new string('я', 300)
        });
        note300.StatusCode.Should().Be(HttpStatusCode.Created);
        var saved = await note300.Content.ReadFromJsonAsync<DirectionDto>(Json);
        saved!.Note.Should().HaveLength(300);

        var badEdit = await staff.PutAsJsonAsync($"/supply/staff/showcase/directions/{created.Id}", new
        {
            resortId = ids.HurghadaId,
            departureFrom = created.DepartureFrom,
            departureTo = created.DepartureTo,
            enabled = true
        });
        badEdit.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await DirectionCountAsync()).Should().Be(2);
        (await LogCountAsync()).Should().Be(2);
        var unchanged = (await ListAsync(staff)).Items.Single(i => i.Id == created.Id);
        unchanged.ResortId.Should().BeNull();
    }

    [Fact]
    public async Task Tk5_DepartureDates_SameDayAnd92DaysOk_93ReversedAndDateTimeRejected()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        var today = _factory.Today;

        var same = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", new
        {
            countryId = ids.CountryId,
            departureCityId = ids.CityId,
            departureFrom = today,
            departureTo = today
        });
        same.StatusCode.Should().Be(HttpStatusCode.Created);

        var span92 = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", new
        {
            countryId = ids.CountryId,
            departureCityId = ids.LedCityId,
            departureFrom = today,
            departureTo = today.AddDays(92)
        });
        span92.StatusCode.Should().Be(HttpStatusCode.Created);

        var span93 = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", new
        {
            sourceId = _factory.SourceId,
            countryId = ids.CountryId,
            departureCityId = ids.CityId,
            departureFrom = today,
            departureTo = today.AddDays(93)
        });
        span93.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var reversed = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", new
        {
            sourceId = _factory.SecondSourceId,
            countryId = ids.CountryId,
            departureCityId = ids.CityId,
            departureFrom = today.AddDays(2),
            departureTo = today
        });
        reversed.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var withTime = await staff.PostAsync("/supply/staff/showcase/directions", new StringContent(
            $$"""{"countryId":"{{ids.CountryId}}","departureCityId":"{{ids.CityId}}","departureFrom":"{{today:yyyy-MM-dd}}T12:00:00","departureTo":"{{today:yyyy-MM-dd}}"}""",
            Encoding.UTF8, "application/json"));
        withTime.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var created = await same.Content.ReadFromJsonAsync<DirectionDto>(Json);
        var edit93 = await staff.PutAsJsonAsync($"/supply/staff/showcase/directions/{created!.Id}", new
        {
            departureFrom = today,
            departureTo = today.AddDays(93),
            enabled = true
        });
        edit93.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var stored = await db.ShowcaseDirections.AsNoTracking().SingleAsync(d => d.Id == created.Id);
        stored.DepartureFrom.Should().Be(today);
        stored.DepartureTo.Should().Be(today);
    }

    [Fact]
    public async Task Tk6_DuplicateDirections_IncludingNullResortAndSource_AndConcurrentCreates_Return409()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();

        var first = await CreateAsync(staff, ids, sourceId: _factory.SourceId);
        var duplicate = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", Body(ids, _factory.SourceId));
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var allSources = await CreateAsync(staff, ids, sourceId: null, cityId: ids.LedCityId);
        var duplicateAll = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", Body(ids, null, ids.LedCityId));
        duplicateAll.StatusCode.Should().Be(HttpStatusCode.Conflict);

        using var a = Staff();
        using var b = Staff();
        var payload = Body(ids, _factory.SecondSourceId, resortId: ids.AntalyaId);
        var concurrent = await Task.WhenAll(
            a.PostAsJsonAsync("/supply/staff/showcase/directions", payload),
            b.PostAsJsonAsync("/supply/staff/showcase/directions", payload));
        concurrent.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.Conflict]);

        var other = await CreateAsync(staff, ids, sourceId: _factory.SourceId, resortId: ids.KemerId);
        var clash = await staff.PutAsJsonAsync($"/supply/staff/showcase/directions/{other.Id}", new
        {
            resortId = (Guid?)null,
            departureFrom = other.DepartureFrom,
            departureTo = other.DepartureTo,
            enabled = true
        });
        clash.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DirectionCountAsync()).Should().Be(4);
        _ = first;
        _ = allSources;
    }

    [Fact]
    public async Task Tk7_ExistingDirectionSurvivesMigration_EditChangesCollect_DisabledIsSkipped()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        var existingId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            db.ShowcaseDirections.Add(new ShowcaseDirection
            {
                Id = existingId,
                SourceId = _factory.SourceId,
                CountryId = ids.CountryId,
                DepartureCityId = ids.CityId,
                DepartureFrom = _factory.Today,
                DepartureTo = _factory.Today.AddDays(10),
                Enabled = true,
                Position = 1,
                Origin = "manual",
                CreatedAt = _factory.Clock.GetUtcNow(),
                UpdatedAt = _factory.Clock.GetUtcNow()
            });
            db.ShowcaseDirectionDays.Add(new ShowcaseDirectionDay
            {
                DirectionId = existingId,
                SourceId = _factory.SourceId,
                Day = _factory.Today,
                RequestsUsed = 3,
                Waiting = false
            });
            await db.SaveChangesAsync();
            await db.Database.MigrateAsync();
        }

        using var staff = Staff();
        var edited = await staff.PutAsJsonAsync($"/supply/staff/showcase/directions/{existingId}", new
        {
            resortId = ids.AntalyaId,
            departureFrom = _factory.Today,
            departureTo = _factory.Today.AddDays(5),
            validUntil = _factory.Today.AddDays(20),
            note = "сезон",
            enabled = true
        });
        edited.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = await edited.Content.ReadFromJsonAsync<DirectionDto>(Json);
        dto!.ResortId.Should().Be(ids.AntalyaId);
        dto.Note.Should().Be("сезон");
        dto.ValidUntil.Should().Be(_factory.Today.AddDays(20));

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            (await db.ShowcaseDirectionDays.SingleAsync(d => d.DirectionId == existingId)).RequestsUsed.Should().Be(3);
        }

        _factory.Adapter.Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.PriceList;
        _factory.Adapter.PriceListOffers = [_factory.Adapter.Offer("H001", "OP1", 75_000, "ref-edit")];
        await RunJobAsync(JobKinds.PriceFrom);
        _factory.Adapter.PriceListScopes.Should().NotBeEmpty();
        _factory.Adapter.PriceListScopes.Should().OnlyContain(s => s.DateTo <= _factory.Today.AddDays(5));

        var disabled = await staff.PostAsync($"/supply/staff/showcase/directions/{existingId}/disable", null);
        disabled.StatusCode.Should().Be(HttpStatusCode.OK);
        var calls = _factory.Adapter.PriceListCalls;
        await RunJobAsync(JobKinds.PriceFrom);
        _factory.Adapter.PriceListCalls.Should().Be(calls);

        var enabled = await staff.PostAsync($"/supply/staff/showcase/directions/{existingId}/enable", null);
        enabled.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk8_ReorderRequiresCompleteUniqueIds_InvalidListLeavesOrderUnchanged()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        var a = await CreateAsync(staff, ids, sourceId: _factory.SourceId);
        var b = await CreateAsync(staff, ids, sourceId: _factory.SourceId, resortId: ids.AntalyaId);
        var c = await CreateAsync(staff, ids, sourceId: _factory.SourceId, resortId: ids.KemerId);

        var reordered = await staff.PutAsJsonAsync("/supply/staff/showcase/directions/order", new { ids = new[] { c.Id, a.Id, b.Id } });
        reordered.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ListAsync(staff)).Items.Select(i => i.Id).Should().Equal(c.Id, a.Id, b.Id);

        (await staff.PutAsJsonAsync("/supply/staff/showcase/directions/order", new { ids = new[] { c.Id, a.Id } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await staff.PutAsJsonAsync("/supply/staff/showcase/directions/order", new { ids = new[] { c.Id, a.Id, a.Id } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await staff.PutAsJsonAsync("/supply/staff/showcase/directions/order", new { ids = new[] { c.Id, a.Id, Guid.NewGuid() } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ListAsync(staff)).Items.Select(i => i.Id).Should().Equal(c.Id, a.Id, b.Id);

        _factory.Adapter.Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.PriceList;
        await RunJobAsync(JobKinds.PriceFrom);
        _factory.Adapter.PriceListScopes.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Tk9_ListShowsStateSpendShareWaitingAndBudget_WithoutCallingSources()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        var direction = await CreateAsync(staff, ids, sourceId: _factory.SourceId);
        var idle = await CreateAsync(staff, ids, sourceId: _factory.SourceId, resortId: ids.KemerId);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var op = await db.Operators.FirstAsync();
            var now = _factory.Clock.GetUtcNow();
            var week = PriceFromRules.WeekStart(_factory.Today.AddDays(3));
            db.PriceFromSnapshots.Add(new PriceFromSnapshot
            {
                HotelId = ids.HotelAntalyaId,
                DepartureCityId = ids.CityId,
                WeekStart = week,
                NightsBucket = 1,
                PriceRub = 80_000,
                MealCode = "AI",
                OperatorId = op.Id,
                SourceId = _factory.SourceId,
                OfferRef = "live",
                ReceivedAt = now,
                ExpiresAt = now.AddHours(6)
            });
            db.PriceFromSnapshots.Add(new PriceFromSnapshot
            {
                HotelId = ids.HotelKemerId,
                DepartureCityId = ids.CityId,
                WeekStart = week,
                NightsBucket = 1,
                PriceRub = 10_000,
                MealCode = "AI",
                OperatorId = op.Id,
                SourceId = _factory.SourceId,
                OfferRef = "expired",
                ReceivedAt = now.AddHours(-7),
                ExpiresAt = now.AddHours(-1)
            });
            db.ShowcaseDirectionDays.Add(new ShowcaseDirectionDay
            {
                DirectionId = direction.Id,
                SourceId = _factory.SourceId,
                Day = _factory.Today,
                RequestsUsed = 4,
                Waiting = true
            });
            db.ShowcaseDirectionDays.Add(new ShowcaseDirectionDay
            {
                DirectionId = direction.Id,
                SourceId = _factory.SourceId,
                Day = _factory.Today.AddDays(-1),
                RequestsUsed = 9,
                Waiting = false
            });
            var budgetRow = await db.SourceBudgetDays.FirstOrDefaultAsync(b =>
                b.SourceId == _factory.SourceId && b.Day == _factory.Today && b.Share == BudgetShareNames.Background);
            if (budgetRow is null)
            {
                db.SourceBudgetDays.Add(new SourceBudgetDay
                {
                    SourceId = _factory.SourceId,
                    Day = _factory.Today,
                    Share = BudgetShareNames.Background,
                    Used = 4
                });
            }
            else
            {
                budgetRow.Used = 4;
            }

            await db.SaveChangesAsync();
        }

        var starts = _factory.Adapter.StartSearchCalls + _factory.Adapter.PriceListCalls;
        var list = await ListAsync(staff);
        (_factory.Adapter.StartSearchCalls + _factory.Adapter.PriceListCalls).Should().Be(starts);

        var row = list.Items.Single(i => i.Id == direction.Id);
        row.HotelsWithPrice.Should().Be(1);
        row.RequestsUsedToday.Should().Be(4);
        row.Waiting.Should().BeTrue();
        row.BackgroundShare.Should().BeGreaterThan(0);
        row.LastUpdatedAt.Should().NotBeNull();
        list.Items.Single(i => i.Id == idle.Id).RequestsUsedToday.Should().Be(0);

        var budget = list.Budgets.Single(b => b.SourceId == _factory.SourceId);
        budget.BackgroundLimit.Should().Be(7500);
        budget.BackgroundUsed.Should().Be(4);
        budget.BackgroundRemaining.Should().Be(7496);
    }

    [Fact]
    public async Task Tk10_ValidUntilDayStillCollects_NextDaySkipsThenHourlyJobDisablesOnce()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        var created = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", new
        {
            sourceId = _factory.SourceId,
            countryId = ids.CountryId,
            departureCityId = ids.CityId,
            validUntil = _factory.Today
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var direction = await created.Content.ReadFromJsonAsync<DirectionDto>(Json);

        _factory.Adapter.Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.PriceList;
        await RunJobAsync(JobKinds.PriceFrom);
        _factory.Adapter.PriceListCalls.Should().BeGreaterThan(0);

        _factory.Clock.Advance(TimeSpan.FromDays(1));
        var calls = _factory.Adapter.PriceListCalls;
        await RunJobAsync(JobKinds.PriceFrom);
        _factory.Adapter.PriceListCalls.Should().Be(calls);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            (await db.ShowcaseDirections.SingleAsync(d => d.Id == direction!.Id)).Enabled.Should().BeTrue();
        }

        var expiry = _factory.Services.GetRequiredService<ShowcaseExpiry>();
        await expiry.RunAsync(CancellationToken.None);
        await expiry.RunAsync(CancellationToken.None);

        var list = await ListAsync(staff);
        var row = list.Items.Single(i => i.Id == direction!.Id);
        row.Enabled.Should().BeFalse();
        row.State.Should().Be("expired");
        row.StateLabel.Should().Be("Отключено по сроку");

        var log = await staff.GetFromJsonAsync<LogPageDto>("/supply/staff/showcase/log?page=1&pageSize=20", Json);
        log!.Items.Count(i => i.Action == "expired" && i.DirectionId == direction!.Id).Should().Be(1);
        log.Items.Single(i => i.Action == "expired").ActorId.Should().BeNull();
        log.Items.Single(i => i.Action == "expired").ActorRole.Should().Be("system");
    }

    [Fact]
    public async Task Tk11_EnableExpiredWithoutExtending_Returns409_AfterExtendOrClearEnableSucceeds()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        var processed = await CreateExpiredAsync(staff, ids, ids.CityId);
        var pending = await CreateExpiredAsync(staff, ids, ids.LedCityId);

        _factory.Clock.Advance(TimeSpan.FromDays(1));
        await _factory.Services.GetRequiredService<ShowcaseExpiry>().RunAsync(CancellationToken.None);

        (await staff.PostAsync($"/supply/staff/showcase/directions/{processed.Id}/enable", null))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await staff.PostAsync($"/supply/staff/showcase/directions/{pending.Id}/enable", null))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        var stillExpired = await staff.PutAsJsonAsync($"/supply/staff/showcase/directions/{pending.Id}", new
        {
            departureFrom = pending.DepartureFrom,
            departureTo = pending.DepartureTo,
            validUntil = pending.ValidUntil,
            enabled = true
        });
        stillExpired.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var extended = await staff.PutAsJsonAsync($"/supply/staff/showcase/directions/{processed.Id}", new
        {
            departureFrom = processed.DepartureFrom,
            departureTo = processed.DepartureTo,
            validUntil = _factory.Today.AddDays(3),
            enabled = false
        });
        extended.StatusCode.Should().Be(HttpStatusCode.OK);
        (await staff.PostAsync($"/supply/staff/showcase/directions/{processed.Id}/enable", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var cleared = await staff.PutAsJsonAsync($"/supply/staff/showcase/directions/{pending.Id}", new
        {
            departureFrom = pending.DepartureFrom,
            departureTo = pending.DepartureTo,
            validUntil = (DateOnly?)null,
            enabled = false
        });
        cleared.StatusCode.Should().Be(HttpStatusCode.OK);
        (await staff.PostAsync($"/supply/staff/showcase/directions/{pending.Id}/enable", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk12_SuccessfulChangesAreLogged_RejectedAreNot_OldRowsAreDeleted()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        using var admin = Client(AppRoles.Admin);
        var created = await CreateAsync(staff, ids, sourceId: _factory.SourceId);
        (await staff.PutAsJsonAsync($"/supply/staff/showcase/directions/{created.Id}", new
        {
            departureFrom = created.DepartureFrom,
            departureTo = created.DepartureTo,
            note = "правка",
            enabled = true
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.PostAsync($"/supply/staff/showcase/directions/{created.Id}/disable", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await staff.PostAsJsonAsync("/supply/staff/showcase/directions", new { countryId = Guid.NewGuid(), departureCityId = ids.CityId }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            db.ShowcaseDirectionLogs.Add(new ShowcaseDirectionLog
            {
                Id = Guid.NewGuid(),
                DirectionId = created.Id,
                At = _factory.Clock.GetUtcNow().AddYears(-1).AddDays(-1),
                ActorRole = "Admin",
                Action = "updated",
                Details = """{"before":{},"after":{}}"""
            });
            await db.SaveChangesAsync();
        }

        var page = await staff.GetFromJsonAsync<LogPageDto>("/supply/staff/showcase/log?page=1&pageSize=2", Json);
        page!.Items.Should().HaveCount(2);
        page.Items.Select(i => i.At).Should().BeInDescendingOrder();
        page.Items.Should().OnlyContain(i => i.ActorId != null && i.Details.Contains("before") && i.Details.Contains("after"));
        page.Total.Should().BeGreaterThan(2);

        await _factory.Services.GetRequiredService<ShowcaseExpiry>().RunAsync(CancellationToken.None);
        var after = await staff.GetFromJsonAsync<LogPageDto>("/supply/staff/showcase/log?page=1&pageSize=50", Json);
        after!.Items.Should().NotContain(i => i.At < _factory.Clock.GetUtcNow().AddYears(-1));
        after.Items.Should().Contain(i => i.Action == "created");
        after.Items.Should().Contain(i => i.Action == "updated");
        after.Items.Should().Contain(i => i.Action == "disabled");
    }

    [Fact]
    public async Task Tk13_SuggestionsAndJobsDoNotChangeDirections_EmptyWithoutRows_NoProviderRegistered()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        var created = await CreateAsync(staff, ids, sourceId: _factory.SourceId);
        await InsertAddSuggestionAsync(ids);
        await InsertDisableSuggestionAsync(created.Id);

        var suggestions = await staff.GetFromJsonAsync<List<SuggestionDto>>("/supply/staff/showcase/suggestions?state=new", Json);
        suggestions.Should().HaveCount(2);
        (await ListAsync(staff)).Items.Should().ContainSingle(i => i.Id == created.Id && i.Enabled);

        await _factory.Services.GetRequiredService<ShowcaseExpiry>().RunAsync(CancellationToken.None);
        _factory.Adapter.Capabilities = SourceCapabilities.Dictionaries | SourceCapabilities.Hotels | SourceCapabilities.PriceList;
        await RunJobAsync(JobKinds.PriceFrom);
        (await ListAsync(staff)).Items.Single().Enabled.Should().BeTrue();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            db.ShowcaseDirectionSuggestions.RemoveRange(db.ShowcaseDirectionSuggestions);
            await db.SaveChangesAsync();
        }

        var empty = await staff.GetFromJsonAsync<List<SuggestionDto>>("/supply/staff/showcase/suggestions?state=new", Json);
        empty.Should().BeEmpty();
        _factory.Services.GetServices<IShowcaseSuggestionProvider>().Should().BeEmpty();
    }

    [Fact]
    public async Task Tk14_AcceptAddAndDisable_ConcurrentDecisionOnce_RejectLeavesDirection_RepeatIs409()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        var existing = await CreateAsync(staff, ids, sourceId: _factory.SourceId);
        var addId = await InsertAddSuggestionAsync(ids, cityId: ids.LedCityId);
        var disableId = await InsertDisableSuggestionAsync(existing.Id);
        var rejectId = await InsertAddSuggestionAsync(ids, cityId: ids.CityId, resortId: ids.KemerId);

        using var a = Staff();
        using var b = Staff();
        var concurrent = await Task.WhenAll(
            a.PostAsync($"/supply/staff/showcase/suggestions/{addId}/accept", null),
            b.PostAsync($"/supply/staff/showcase/suggestions/{addId}/accept", null));
        concurrent.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        concurrent.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);

        var list = await ListAsync(staff);
        list.Items.Should().Contain(i => i.Origin == "suggested" && i.DepartureCityId == ids.LedCityId);

        (await staff.PostAsync($"/supply/staff/showcase/suggestions/{disableId}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ListAsync(staff)).Items.Single(i => i.Id == existing.Id).Enabled.Should().BeFalse();

        (await staff.PostAsync($"/supply/staff/showcase/suggestions/{rejectId}/reject", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await DirectionCountAsync()).Should().Be(2);
        (await SuggestionStateAsync(rejectId)).Should().Be("rejected");

        (await staff.PostAsync($"/supply/staff/showcase/suggestions/{addId}/accept", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await staff.PostAsync($"/supply/staff/showcase/suggestions/{disableId}/reject", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var log = await staff.GetFromJsonAsync<LogPageDto>("/supply/staff/showcase/log?page=1&pageSize=50", Json);
        log!.Items.Should().Contain(i => i.Action == "suggestion_accepted");
        log.Items.Should().Contain(i => i.Action == "suggestion_rejected" && i.DirectionId == null);
    }

    [Fact]
    public async Task Tk15_AcceptDuplicateOrUnknownDictionary_LeavesSuggestionNew()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        await CreateAsync(staff, ids, sourceId: _factory.SourceId);
        var duplicateId = await InsertAddSuggestionAsync(ids);
        var unknownId = await InsertAddSuggestionAsync(ids, countryId: Guid.NewGuid());
        var beforeDirections = await DirectionCountAsync();
        var beforeLog = await LogCountAsync();

        (await staff.PostAsync($"/supply/staff/showcase/suggestions/{duplicateId}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await staff.PostAsync($"/supply/staff/showcase/suggestions/{unknownId}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await SuggestionStateAsync(duplicateId)).Should().Be("new");
        (await SuggestionStateAsync(unknownId)).Should().Be("new");
        (await DirectionCountAsync()).Should().Be(beforeDirections);
        (await LogCountAsync()).Should().Be(beforeLog);
    }

    [Fact]
    public async Task UnknownDirectionOrSuggestion_Returns404()
    {
        await PrepareCatalogAsync();
        using var staff = Staff();
        var missing = Guid.NewGuid();
        (await staff.PutAsJsonAsync($"/supply/staff/showcase/directions/{missing}", new
        {
            departureFrom = _factory.Today,
            departureTo = _factory.Today.AddDays(1),
            enabled = true
        })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await staff.PostAsync($"/supply/staff/showcase/suggestions/{missing}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task IncompletePut_AndCreateWithPastValidUntil_AreRejected()
    {
        await PrepareCatalogAsync();
        var ids = await CatalogAsync();
        using var staff = Staff();
        var created = await CreateAsync(staff, ids, sourceId: _factory.SourceId);

        var incomplete = await staff.PutAsJsonAsync($"/supply/staff/showcase/directions/{created.Id}", new { note = "без дат" });
        incomplete.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var unchanged = (await ListAsync(staff)).Items.Single(i => i.Id == created.Id);
        unchanged.DepartureFrom.Should().Be(created.DepartureFrom);
        unchanged.DepartureTo.Should().Be(created.DepartureTo);
        unchanged.Enabled.Should().BeTrue();

        var expired = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", new
        {
            sourceId = _factory.SourceId,
            countryId = ids.CountryId,
            departureCityId = ids.LedCityId,
            validUntil = _factory.Today.AddDays(-1),
            enabled = true
        });
        expired.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DirectionCountAsync()).Should().Be(1);
    }

    private async Task PrepareCatalogAsync()
    {
        await _factory.ResetAsync();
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

    private async Task RunJobAsync(string jobKind)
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
            await Task.Delay(25);
        }

        finished.Should().NotBeNull();
        finished!.Status.Should().Be("succeeded", finished.ErrorMessage);
    }

    private async Task<CatalogIds> CatalogAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return new CatalogIds(
            (await db.Countries.SingleAsync(c => c.Name == "Турция")).Id,
            (await db.Countries.SingleAsync(c => c.Name == "Египет")).Id,
            (await db.DepartureCities.SingleAsync(c => c.Name == "Москва")).Id,
            (await db.DepartureCities.SingleAsync(c => c.Name == "Петербург")).Id,
            (await db.Resorts.SingleAsync(r => r.Name == "Анталья")).Id,
            (await db.Resorts.SingleAsync(r => r.Name == "Кемер")).Id,
            (await db.Resorts.SingleAsync(r => r.Name == "Хургада")).Id,
            (await db.Hotels.SingleAsync(h => h.Name == "Отель TR 1")).Id,
            (await db.Hotels.SingleAsync(h => h.Name == "Отель TR 2")).Id);
    }

    private async Task<DirectionDto> CreateAsync(
        HttpClient staff, CatalogIds ids, Guid? sourceId, Guid? cityId = null, Guid? resortId = null)
    {
        var response = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", Body(ids, sourceId, cityId, resortId));
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<DirectionDto>(Json))!;
    }

    private async Task<DirectionDto> CreateExpiredAsync(HttpClient staff, CatalogIds ids, Guid cityId)
    {
        var response = await staff.PostAsJsonAsync("/supply/staff/showcase/directions", new
        {
            sourceId = _factory.SourceId,
            countryId = ids.CountryId,
            departureCityId = cityId,
            validUntil = _factory.Today
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<DirectionDto>(Json))!;
    }

    private static object Body(CatalogIds ids, Guid? sourceId, Guid? cityId = null, Guid? resortId = null) => new
    {
        sourceId,
        countryId = ids.CountryId,
        departureCityId = cityId ?? ids.CityId,
        resortId
    };

    private async Task AssertBadCreate(HttpClient staff, object body)
    {
        var before = await DirectionCountAsync();
        var logs = await LogCountAsync();
        (await staff.PostAsJsonAsync("/supply/staff/showcase/directions", body)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DirectionCountAsync()).Should().Be(before);
        (await LogCountAsync()).Should().Be(logs);
    }

    private async Task<DirectionListDto> ListAsync(HttpClient staff)
        => (await staff.GetFromJsonAsync<DirectionListDto>("/supply/staff/showcase/directions", Json))!;

    private async Task<Guid> InsertAddSuggestionAsync(
        CatalogIds ids, Guid? cityId = null, Guid? resortId = null, Guid? countryId = null)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var row = new ShowcaseDirectionSuggestion
        {
            Id = Guid.NewGuid(),
            Kind = "add",
            SourceId = _factory.SourceId,
            CountryId = countryId ?? ids.CountryId,
            DepartureCityId = cityId ?? ids.CityId,
            ResortId = resortId,
            DepartureFrom = _factory.Today,
            DepartureTo = _factory.Today.AddDays(14),
            Reason = "спрос",
            EstimatedRequestsPerDay = 12,
            State = "new",
            Provider = "test",
            CreatedAt = _factory.Clock.GetUtcNow()
        };
        db.ShowcaseDirectionSuggestions.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    }

    private async Task<Guid> InsertDisableSuggestionAsync(Guid directionId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var direction = await db.ShowcaseDirections.SingleAsync(d => d.Id == directionId);
        var row = new ShowcaseDirectionSuggestion
        {
            Id = Guid.NewGuid(),
            Kind = "disable",
            DirectionId = directionId,
            SourceId = direction.SourceId,
            CountryId = direction.CountryId,
            DepartureCityId = direction.DepartureCityId,
            ResortId = direction.ResortId,
            DepartureFrom = direction.DepartureFrom,
            DepartureTo = direction.DepartureTo,
            Reason = "сезон закончился",
            EstimatedRequestsPerDay = 0,
            State = "new",
            Provider = "test",
            CreatedAt = _factory.Clock.GetUtcNow()
        };
        db.ShowcaseDirectionSuggestions.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    }

    private async Task<int> DirectionCountAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SupplierDbContext>().ShowcaseDirections.CountAsync();
    }

    private async Task<int> LogCountAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SupplierDbContext>().ShowcaseDirectionLogs.CountAsync();
    }

    private async Task<string> SuggestionStateAsync(Guid id)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<SupplierDbContext>()
            .ShowcaseDirectionSuggestions.AsNoTracking().SingleAsync(s => s.Id == id)).State;
    }

    private static List<StaffCall> StaffCalls(Guid directionId, Guid suggestionId) =>
    [
        new(HttpMethod.Get, "/supply/staff/showcase/directions", true),
        new(HttpMethod.Post, "/supply/staff/showcase/directions", false, new { countryId = Guid.NewGuid(), departureCityId = Guid.NewGuid() }),
        new(HttpMethod.Put, $"/supply/staff/showcase/directions/{directionId}", false, new { departureFrom = "2026-03-10", departureTo = "2026-03-24", enabled = true }),
        new(HttpMethod.Post, $"/supply/staff/showcase/directions/{directionId}/disable", false),
        new(HttpMethod.Post, $"/supply/staff/showcase/directions/{directionId}/enable", false),
        new(HttpMethod.Put, "/supply/staff/showcase/directions/order", false, new { ids = new[] { directionId } }),
        new(HttpMethod.Get, "/supply/staff/showcase/suggestions?state=new", true),
        new(HttpMethod.Post, $"/supply/staff/showcase/suggestions/{suggestionId}/accept", false),
        new(HttpMethod.Post, $"/supply/staff/showcase/suggestions/{suggestionId}/reject", false),
        new(HttpMethod.Get, "/supply/staff/showcase/log?page=1&pageSize=10", true)
    ];

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, StaffCall call)
    {
        var request = new HttpRequestMessage(call.Method, call.Path);
        if (call.Body is not null)
            request.Content = JsonContent.Create(call.Body);
        return await client.SendAsync(request);
    }

    private HttpClient Anonymous() => _factory.CreateClient();

    private HttpClient Staff() => Client(AppRoles.Manager, ManagerRights.Showcase);

    private HttpClient Client(string role, params string[] rights)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(Guid.NewGuid(), role, rights));
        return client;
    }

    private sealed record StaffCall(HttpMethod Method, string Path, bool IsRead, object? Body = null);
    private sealed record CatalogIds(
        Guid CountryId, Guid EgyptId, Guid CityId, Guid LedCityId, Guid AntalyaId, Guid KemerId, Guid HurghadaId,
        Guid HotelAntalyaId, Guid HotelKemerId);
    private sealed record DirectionDto(
        Guid Id, Guid? SourceId, Guid CountryId, Guid DepartureCityId, Guid? ResortId,
        DateOnly DepartureFrom, DateOnly DepartureTo, bool Enabled, DateOnly? ValidUntil, int Position,
        string Origin, string? Note, string State, string StateLabel, DateTimeOffset? LastUpdatedAt,
        int HotelsWithPrice, int RequestsUsedToday, decimal BackgroundShare, bool Waiting);
    private sealed record DirectionListDto(List<DirectionDto> Items, List<BudgetDto> Budgets);
    private sealed record BudgetDto(Guid SourceId, int DailyLimit, int BackgroundLimit, int BackgroundUsed, int BackgroundRemaining);
    private sealed record SuggestionDto(Guid Id, string Kind, string State, string Reason, int EstimatedRequestsPerDay);
    private sealed record LogPageDto(List<LogItemDto> Items, int Total, int Page, int PageSize);
    private sealed record LogItemDto(Guid Id, Guid? DirectionId, DateTimeOffset At, Guid? ActorId, string ActorRole, string Action, string Details);
    private sealed record StartRunResponse(Guid RunId);
    private sealed record SourceRunListDto(List<SourceRunDto> Items);
    private sealed record SourceRunDto(Guid Id, string Status, string? ErrorMessage);
}
