using System.Text.Json;
using TravelAgency.Supplier.Adapters.DemoAggregator;
using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Adapters.ContractTests;

/// <summary>Сценарии ТК-2..ТК-8 демонстрационного агрегатора. Часы фальшивые, календарных дат в данных нет.</summary>
public sealed class DemoAggregatorScenarioTests
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    [Fact]
    public async Task Tk2_SameSeedAndClock_RepeatData_OtherSeedDiffers()
    {
        var clock = DemoAggregatorAdapterFactory.Clock();
        var left = DemoAggregatorAdapterFactory.Create(clock, seed: 446);
        var right = DemoAggregatorAdapterFactory.Create(clock, seed: 446);
        var other = DemoAggregatorAdapterFactory.Create(clock, seed: 447);

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var leftSnap = await SnapshotAsync(left, today);
        var rightSnap = await SnapshotAsync(right, today);
        var otherSnap = await SnapshotAsync(other, today);

        rightSnap.Should().Be(leftSnap);
        otherSnap.Should().NotBe(leftSnap);
    }

    [Fact]
    public async Task Tk3_DepartureDatesFollowToday_AndRestoreWithClock()
    {
        var clock = new MutableClock(DemoAggregatorAdapterFactory.AnchorInstant);
        var adapter = DemoAggregatorAdapterFactory.Create(clock);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        var first = await OfferDatesAsync(adapter, today);
        first.Should().NotBeEmpty();
        first.Should().OnlyContain(d => d >= today);
        AssertNoCalendarDates(await CatalogTextAsync(adapter));

        clock.SetUtcNow(DemoAggregatorAdapterFactory.AnchorInstant.AddDays(5));
        var shiftedToday = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var shifted = await OfferDatesAsync(adapter, shiftedToday);
        shifted.Should().NotBeEmpty();
        shifted.Min().Should().Be(first.Min().AddDays(5));
        shifted.Should().OnlyContain(d => d >= shiftedToday);
        AssertNoCalendarDates(await CatalogTextAsync(adapter));

        clock.SetUtcNow(DemoAggregatorAdapterFactory.AnchorInstant);
        var restored = await OfferDatesAsync(adapter, today);
        restored.Should().Equal(first);
        (await SnapshotAsync(adapter, today)).Should().Be(await SnapshotAsync(DemoAggregatorAdapterFactory.Create(DemoAggregatorAdapterFactory.Clock()), today));
    }

    [Fact]
    public async Task Tk4_CatalogSizesReferencesUniqueCodesAndCursorPaging()
    {
        var adapter = DemoAggregatorAdapterFactory.Create();
        var countries = await ReadDictionaryAsync(adapter, DictionaryKind.Countries);
        var resorts = await ReadDictionaryAsync(adapter, DictionaryKind.Resorts);
        var cities = await ReadDictionaryAsync(adapter, DictionaryKind.DepartureCities);
        var meals = await ReadDictionaryAsync(adapter, DictionaryKind.Meals);
        var operators = await ReadDictionaryAsync(adapter, DictionaryKind.Operators);
        var categories = await ReadDictionaryAsync(adapter, DictionaryKind.HotelCategories);
        var currencies = await ReadDictionaryAsync(adapter, DictionaryKind.Currencies);
        var hotels = await ReadHotelsAsync(adapter);

        countries.Should().HaveCount(6);
        resorts.Should().HaveCount(30);
        cities.Should().HaveCount(3);
        operators.Should().HaveCount(8);
        hotels.Should().HaveCount(300);
        meals.Should().NotBeEmpty();
        categories.Should().NotBeEmpty();
        currencies.Should().NotBeEmpty();

        UniqueCodes(countries);
        UniqueCodes(resorts);
        UniqueCodes(cities);
        UniqueCodes(meals);
        UniqueCodes(operators);
        UniqueCodes(categories);
        UniqueCodes(currencies);
        hotels.Select(h => h.Code).Should().OnlyHaveUniqueItems();

        var countryCodes = countries.Select(c => c.Code).ToHashSet(StringComparer.Ordinal);
        var resortCodes = resorts.Select(r => r.Code).ToHashSet(StringComparer.Ordinal);
        resorts.Should().OnlyContain(r => r.ParentCode != null && countryCodes.Contains(r.ParentCode));
        hotels.Should().OnlyContain(h => countryCodes.Contains(h.CountryCode) && resortCodes.Contains(h.ResortCode));
        foreach (var hotel in hotels)
        {
            var resort = resorts.Single(r => r.Code == hotel.ResortCode);
            resort.ParentCode.Should().Be(hotel.CountryCode);
        }
    }

    [Fact]
    public async Task Tk5_SearchPollsGrowProgress_OffersMatchQuery_HotelSoldBySeveralOperators()
    {
        var adapter = DemoAggregatorAdapterFactory.Create();
        var today = DateOnly.FromDateTime(DemoAggregatorAdapterFactory.AnchorInstant.UtcDateTime);
        var query = new SourceSearchQuery(
            "MOW", "TR", [], [], today.AddDays(14), today.AddDays(21),
            7, 10, 2, [], ["AI"], 3);

        var hotels = (await ReadHotelsAsync(adapter)).ToDictionary(h => h.Code, StringComparer.Ordinal);
        var handle = await adapter.StartSearchAsync(query, CancellationToken.None);
        handle.SourceSearchId.Should().NotBeNullOrWhiteSpace();

        var polls = new List<SearchPoll>();
        SearchPoll poll;
        do
        {
            poll = await adapter.PollSearchAsync(handle, CancellationToken.None);
            polls.Add(poll);
        } while (!poll.Completed && polls.Count < 20);

        polls.Count.Should().BeGreaterThan(1);
        polls.Should().OnlyContain(p => p.ProgressPercent >= 0 && p.ProgressPercent <= 100);
        for (var i = 1; i < polls.Count; i++)
            polls[i].ProgressPercent.Should().BeGreaterThanOrEqualTo(polls[i - 1].ProgressPercent);
        polls.Take(polls.Count - 1).Should().OnlyContain(p => p.ProgressPercent < 100 && !p.Completed);
        polls[^1].ProgressPercent.Should().Be(100);
        polls[^1].Completed.Should().BeTrue();

        var offers = polls.SelectMany(p => p.Offers).ToList();
        offers.Should().NotBeEmpty();
        foreach (var offer in offers)
        {
            offer.DepartureCityCode.Should().Be(query.DepartureCityCode);
            hotels.Should().ContainKey(offer.HotelCode);
            hotels[offer.HotelCode].CountryCode.Should().Be(query.CountryCode);
            offer.DepartureDate.Should().BeOnOrAfter(query.DateFrom).And.BeOnOrBefore(query.DateTo);
            offer.Nights.Should().BeInRange(query.NightsFrom, query.NightsTo);
            offer.Adults.Should().Be(query.Adults);
            offer.ChildAges.Should().Equal(query.ChildAges);
            query.MealCodes.Should().Contain(offer.MealCode);
            hotels[offer.HotelCode].Stars.Should().BeGreaterThanOrEqualTo(query.StarsFrom!.Value);
        }

        offers.GroupBy(o => o.HotelCode)
            .Should().Contain(g => g.Select(o => o.OperatorCode).Distinct(StringComparer.Ordinal).Count() > 1);
    }

    [Fact]
    public async Task Tk6_ActualizeSharesRepeatAndUnknownRef()
    {
        var adapter = DemoAggregatorAdapterFactory.Create();
        var today = DateOnly.FromDateTime(DemoAggregatorAdapterFactory.AnchorInstant.UtcDateTime);
        var offers = await CollectOffersAsync(adapter, today);
        offers.Select(o => o.SourceOfferRef).Should().OnlyHaveUniqueItems();
        offers.Count.Should().BeGreaterThanOrEqualTo(200);

        var confirmed = 0;
        var changed = 0;
        var missing = 0;
        foreach (var offer in offers)
        {
            var first = await adapter.ActualizeAsync(new SourceOfferRef(offer.SourceOfferRef), CancellationToken.None);
            var second = await adapter.ActualizeAsync(new SourceOfferRef(offer.SourceOfferRef), CancellationToken.None);
            second.Status.Should().Be(first.Status);
            second.TotalPrice.Should().Be(first.TotalPrice);

            switch (first.Status)
            {
                case ActualizeStatus.Confirmed:
                    confirmed++;
                    first.TotalPrice.Should().Be(offer.Price);
                    break;
                case ActualizeStatus.PriceChanged:
                    changed++;
                    first.TotalPrice.Should().NotBeNull();
                    first.TotalPrice.Should().NotBe(offer.Price);
                    first.Offer.Should().NotBeNull();
                    first.Offer!.Price.Should().Be(first.TotalPrice);
                    break;
                case ActualizeStatus.NotAvailable:
                    missing++;
                    break;
                default:
                    throw new InvalidOperationException($"Неожиданный статус актуализации {first.Status}.");
            }
        }

        var total = (double)offers.Count;
        (confirmed / total).Should().BeApproximately(DemoAggregatorAdapter.ActualizeConfirmedShare, 0.08);
        (changed / total).Should().BeApproximately(DemoAggregatorAdapter.ActualizePriceChangedShare, 0.08);
        (missing / total).Should().BeApproximately(DemoAggregatorAdapter.ActualizeNotAvailableShare, 0.08);
        confirmed.Should().BePositive();
        changed.Should().BePositive();
        missing.Should().BePositive();

        var unknown = await adapter.Invoking(a => a.ActualizeAsync(new SourceOfferRef("missing-offer-ref"), CancellationToken.None))
            .Should().NotThrowAsync();
        unknown.Subject.Status.Should().BeOneOf(ActualizeStatus.NotAvailable, ActualizeStatus.Failed);
    }

    [Fact]
    public async Task Tk7_HotOffersRespectCityAndCountry_HealthOkWhenNoErrors()
    {
        var clock = DemoAggregatorAdapterFactory.Clock();
        var adapter = DemoAggregatorAdapterFactory.Create(clock);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var hotels = (await ReadHotelsAsync(adapter)).ToDictionary(h => h.Code, StringComparer.Ordinal);

        var all = await adapter.GetHotOffersAsync(new HotOfferScope("MOW", null), CancellationToken.None);
        all.Offers.Should().NotBeEmpty();
        all.Offers.Should().OnlyContain(o => o.DepartureCityCode == "MOW" && o.DepartureDate >= today);

        var turkey = await adapter.GetHotOffersAsync(new HotOfferScope("MOW", "TR"), CancellationToken.None);
        turkey.Offers.Should().NotBeEmpty();
        turkey.Offers.Should().OnlyContain(o =>
            o.DepartureCityCode == "MOW"
            && hotels[o.HotelCode].CountryCode == "TR"
            && o.DepartureDate >= today);

        var health = await adapter.CheckHealthAsync(CancellationToken.None);
        health.Ok.Should().BeTrue();
    }

    [Fact]
    public async Task SearchTrim_KeepsNewestAndRecentSessions()
    {
        var adapter = DemoAggregatorAdapterFactory.Create();
        var today = DateOnly.FromDateTime(DemoAggregatorAdapterFactory.AnchorInstant.UtcDateTime);
        var query = new SourceSearchQuery(
            "MOW", "TR", [], [], today.AddDays(14), today.AddDays(21),
            7, 10, 2, [], ["AI"], 3);

        SearchHandle? first = null;
        SearchHandle? latest = null;
        for (var i = 0; i < 201; i++)
        {
            latest = await adapter.StartSearchAsync(query, CancellationToken.None);
            first ??= latest;
        }

        var newest = await adapter.PollSearchAsync(latest!, CancellationToken.None);
        newest.ProgressPercent.Should().BeGreaterThan(0);

        await adapter.Invoking(a => a.PollSearchAsync(first!, CancellationToken.None))
            .Should().ThrowAsync<SourceContractException>();
    }

    [Fact]
    public async Task Tk8_LatencyErrorsAndCancellation()
    {
        var clock = DemoAggregatorAdapterFactory.Clock();
        var quiet = DemoAggregatorAdapterFactory.Create(clock, latencyMs: 0, errorShare: 0);
        var started = clock.GetUtcNow();
        await quiet.CheckHealthAsync(CancellationToken.None);
        await quiet.GetDictionaryAsync(DictionaryKind.Countries, null, CancellationToken.None);
        clock.GetUtcNow().Should().Be(started);

        var failing = DemoAggregatorAdapterFactory.Create(clock, seed: 446, latencyMs: 0, errorShare: 0.45);
        var twin = DemoAggregatorAdapterFactory.Create(clock, seed: 446, latencyMs: 0, errorShare: 0.45);
        var otherSeed = DemoAggregatorAdapterFactory.Create(clock, seed: 999, latencyMs: 0, errorShare: 0.45);

        var firstOutcomes = await CallOutcomesAsync(failing);
        var twinOutcomes = await CallOutcomesAsync(twin);
        var otherOutcomes = await CallOutcomesAsync(otherSeed);
        twinOutcomes.Should().Equal(firstOutcomes);
        otherOutcomes.Should().NotEqual(firstOutcomes);
        firstOutcomes.Should().Contain(o => o != "ok");
        firstOutcomes.Should().Contain("ok");
        firstOutcomes.Where(o => o != "ok").Should().OnlyContain(o =>
            o == nameof(SourceUnavailableException)
            || o == nameof(SourceRateLimitedException)
            || o == nameof(SourceContractException)
            || o == nameof(SourceTimeoutException));

        var slowClock = DemoAggregatorAdapterFactory.Clock();
        var slow = DemoAggregatorAdapterFactory.Create(slowClock, latencyMs: 5_000, errorShare: 0);
        using var cts = new CancellationTokenSource();
        var pending = slow.GetDictionaryAsync(DictionaryKind.Countries, null, cts.Token);
        pending.IsCompleted.Should().BeFalse();
        cts.Cancel();
        await slow.Invoking(_ => pending).Should().ThrowAsync<OperationCanceledException>();
    }

    private static async Task<string> SnapshotAsync(ISourceAdapter adapter, DateOnly today)
    {
        var payload = new
        {
            Dictionaries = await ReadAllDictionariesAsync(adapter),
            Hotels = await ReadHotelsAsync(adapter),
            Search = await CollectOffersAsync(adapter, today),
            Hot = (await adapter.GetHotOffersAsync(new HotOfferScope("MOW", "TR"), CancellationToken.None)).Offers,
            Actualize = await ActualizeFirstAsync(adapter, today)
        };
        return JsonSerializer.Serialize(payload, Json);
    }

    private static async Task<ActualizeResult> ActualizeFirstAsync(ISourceAdapter adapter, DateOnly today)
    {
        var offers = await CollectOffersAsync(adapter, today);
        return await adapter.ActualizeAsync(new SourceOfferRef(offers[0].SourceOfferRef), CancellationToken.None);
    }

    private static async Task<List<DateOnly>> OfferDatesAsync(ISourceAdapter adapter, DateOnly today)
    {
        var search = await CollectOffersAsync(adapter, today);
        var hot = await adapter.GetHotOffersAsync(new HotOfferScope("MOW", null), CancellationToken.None);
        return search.Concat(hot.Offers).Select(o => o.DepartureDate).OrderBy(d => d).ToList();
    }

    private static async Task<string> CatalogTextAsync(ISourceAdapter adapter)
    {
        var dictionaries = await ReadAllDictionariesAsync(adapter);
        var hotels = await ReadHotelsAsync(adapter);
        return JsonSerializer.Serialize(new { dictionaries, hotels }, Json);
    }

    private static void AssertNoCalendarDates(string text)
        => text.Should().NotMatchRegex(@"\d{4}-\d{2}-\d{2}");

    private static async Task<Dictionary<string, List<DictionaryItem>>> ReadAllDictionariesAsync(ISourceAdapter adapter)
    {
        var result = new Dictionary<string, List<DictionaryItem>>(StringComparer.Ordinal);
        foreach (var kind in Enum.GetValues<DictionaryKind>())
            result[kind.ToString()] = await ReadDictionaryAsync(adapter, kind);
        return result;
    }

    private static async Task<List<DictionaryItem>> ReadDictionaryAsync(ISourceAdapter adapter, DictionaryKind kind)
    {
        var items = new List<DictionaryItem>();
        string? cursor = null;
        var guard = 0;
        do
        {
            var page = await adapter.GetDictionaryAsync(kind, cursor, CancellationToken.None);
            items.AddRange(page.Items);
            cursor = page.NextCursor;
            guard++;
        } while (!string.IsNullOrEmpty(cursor) && guard < 50);

        cursor.Should().BeNullOrEmpty();
        return items;
    }

    private static async Task<List<SourceHotel>> ReadHotelsAsync(ISourceAdapter adapter)
    {
        var items = new List<SourceHotel>();
        string? cursor = null;
        var guard = 0;
        do
        {
            var page = await adapter.GetHotelsAsync(null, cursor, CancellationToken.None);
            items.AddRange(page.Items);
            cursor = page.NextCursor;
            guard++;
        } while (!string.IsNullOrEmpty(cursor) && guard < 50);

        cursor.Should().BeNullOrEmpty();
        items.Select(h => h.Code).Should().OnlyHaveUniqueItems();
        return items;
    }

    private static void UniqueCodes(IReadOnlyList<DictionaryItem> items)
        => items.Select(i => i.Code).Should().OnlyHaveUniqueItems();

    private static async Task<List<SourceOffer>> CollectOffersAsync(ISourceAdapter adapter, DateOnly today)
    {
        var offers = new List<SourceOffer>();
        foreach (var country in new[] { "TR", "EG", "TH" })
        {
            var query = new SourceSearchQuery(
                "MOW", country, [], [], today.AddDays(7), today.AddDays(28),
                7, 14, 2, [], [], null);
            var handle = await adapter.StartSearchAsync(query, CancellationToken.None);
            SearchPoll poll;
            var guard = 0;
            do
            {
                poll = await adapter.PollSearchAsync(handle, CancellationToken.None);
                offers.AddRange(poll.Offers);
                guard++;
            } while (!poll.Completed && guard < 20);
        }

        return offers
            .GroupBy(o => o.SourceOfferRef, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();
    }

    private static async Task<List<string>> CallOutcomesAsync(ISourceAdapter adapter)
    {
        var outcomes = new List<string>();
        for (var i = 0; i < 24; i++)
        {
            outcomes.Add(await OutcomeAsync(() => adapter.GetDictionaryAsync(DictionaryKind.Countries, i % 2 == 0 ? null : "0", CancellationToken.None)));
            outcomes.Add(await OutcomeAsync(() => adapter.CheckHealthAsync(CancellationToken.None)));
            outcomes.Add(await OutcomeAsync(() => adapter.GetHotelsAsync("TR", null, CancellationToken.None)));
        }

        return outcomes;
    }

    private static async Task<string> OutcomeAsync(Func<Task> call)
    {
        try
        {
            await call();
            return "ok";
        }
        catch (Exception ex) when (ex is SourceUnavailableException or SourceRateLimitedException or SourceContractException)
        {
            return ex.GetType().Name;
        }
    }
}
