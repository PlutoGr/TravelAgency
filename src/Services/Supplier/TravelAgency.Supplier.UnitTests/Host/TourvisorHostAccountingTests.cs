using Microsoft.EntityFrameworkCore;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Sources;

namespace TravelAgency.Supplier.UnitTests.Host;

public sealed class TourvisorHostAccountingTests : IClassFixture<TourvisorHostTestKit>
{
    private readonly TourvisorHostTestKit _kit;

    public TourvisorHostAccountingTests(TourvisorHostTestKit kit) => _kit = kit;

    [Fact]
    public async Task Tk7_DemoAggregator_KeepsSinglePerMinuteWindow()
    {
        await _kit.ResetAsync();
        await _kit.WithDbAsync(async db =>
        {
            var demo = await db.Sources.SingleAsync(s => s.Id == _kit.DemoId);
            demo.PerMinuteLimit = 2;
            await db.SaveChangesAsync();
            return 0;
        });
        await _kit.Host.ReloadAsync(CancellationToken.None);
        ((TravelAgency.Supplier.Infrastructure.Hosting.SourceHost)_kit.Host).ResetLimitsForTests();

        var tasks = Enumerable.Range(0, 4).Select(_ =>
            _kit.Host.ExecuteAsync(_kit.DemoId, BudgetShareKind.Visitors, "CheckHealth",
                SourceCapabilities.None, (a, ct) => a.CheckHealthAsync(ct), CancellationToken.None)).ToArray();

        await HostWait.UntilAsync(() => _kit.Demo.Calls >= 2);
        await Task.Delay(80);
        _kit.Demo.Calls.Should().Be(2);

        await HostWait.PumpUntilAsync(_kit.Clock, Task.WhenAll(tasks), TimeSpan.FromSeconds(5));
        _kit.Demo.Calls.Should().Be(4);
    }

    [Fact]
    public void Tk9_TourvisorBudgetShares_AreEighteenHundredSevenFiftyFourFifty()
    {
        var shares = BudgetShares.Default;
        shares.LimitOf(BudgetShareNames.Visitors, 3000).Should().Be(1800);
        shares.LimitOf(BudgetShareNames.Background, 3000).Should().Be(750);
        shares.LimitOf(BudgetShareNames.Actualization, 3000).Should().Be(450);
    }

    [Fact]
    public async Task Tk19_ReferenceWindow_Allows120ThenWaitsForNextMinute()
    {
        await _kit.ResetAsync();
        _kit.Tourvisor.DefaultGroup = SourceHttpGroup.Reference;

        for (var i = 0; i < 120; i++)
        {
            await _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "GetDictionary",
                SourceCapabilities.Dictionaries,
                (a, ct) => a.GetDictionaryAsync(DictionaryKind.Countries, null, ct),
                CancellationToken.None);
        }

        _kit.Tourvisor.HttpCalls.Should().Be(120);

        var blocked = _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "GetDictionary",
            SourceCapabilities.Dictionaries,
            (a, ct) => a.GetDictionaryAsync(DictionaryKind.Countries, null, ct),
            CancellationToken.None);
        await Task.Delay(80);
        blocked.IsCompleted.Should().BeFalse();
        _kit.Tourvisor.HttpCalls.Should().Be(120);

        _kit.Clock.Advance(TimeSpan.FromMinutes(1));
        await blocked;
        _kit.Tourvisor.HttpCalls.Should().Be(121);
    }

    [Fact]
    public async Task Tk20_BackgroundReference_StopsAt100_ForegroundStillPasses()
    {
        await _kit.ResetAsync();

        for (var i = 0; i < 100; i++)
        {
            await _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Background, "GetHotelDetails",
                SourceCapabilities.HotelDetails,
                (a, ct) => a.GetHotelDetailsAsync("H1", ct),
                CancellationToken.None);
        }

        var blocked = _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Background, "GetHotelDetails",
            SourceCapabilities.HotelDetails,
            (a, ct) => a.GetHotelDetailsAsync("H1", ct),
            CancellationToken.None);
        await Task.Delay(80);
        blocked.IsCompleted.Should().BeFalse();
        _kit.Tourvisor.HttpCalls.Should().Be(100);

        await _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "GetDictionary",
            SourceCapabilities.Dictionaries,
            (a, ct) => a.GetDictionaryAsync(DictionaryKind.Countries, null, ct),
            CancellationToken.None);
        _kit.Tourvisor.HttpCalls.Should().Be(101);

        _kit.Clock.Advance(TimeSpan.FromMinutes(1));
        await blocked;
    }

    [Fact]
    public async Task Tk21_SearchWindow_Allows300ThenWaitsForNextMinute()
    {
        await _kit.ResetAsync();

        for (var i = 0; i < 300; i++)
        {
            await _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "PollSearch",
                SourceCapabilities.OnlineSearch,
                (a, ct) => a.PollSearchAsync(new SearchHandle("s", TourvisorHostTestKit.NoonMoscowUtc), ct),
                CancellationToken.None);
        }

        _kit.Tourvisor.HttpCalls.Should().Be(300);

        var blocked = _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "GetTour",
            SourceCapabilities.TourDetails,
            (a, ct) => a.GetTourAsync(new SourceOfferRef("t1"), ct),
            CancellationToken.None);
        await Task.Delay(80);
        blocked.IsCompleted.Should().BeFalse();
        _kit.Tourvisor.HttpCalls.Should().Be(300);

        _kit.Clock.Advance(TimeSpan.FromMinutes(1));
        await blocked;
        _kit.Tourvisor.HttpCalls.Should().Be(301);
    }

    [Fact]
    public async Task Tk23_ReferenceAndSearchWindows_DoNotConsumeEachOther()
    {
        await _kit.ResetAsync();

        for (var i = 0; i < 120; i++)
        {
            await _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "GetDictionary",
                SourceCapabilities.Dictionaries,
                (a, ct) => a.GetDictionaryAsync(DictionaryKind.Countries, null, ct),
                CancellationToken.None);
        }

        var searchWhileReferenceFull = _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "PollSearch",
            SourceCapabilities.OnlineSearch,
            (a, ct) => a.PollSearchAsync(new SearchHandle("s", TourvisorHostTestKit.NoonMoscowUtc), ct),
            CancellationToken.None);
        await searchWhileReferenceFull;
        searchWhileReferenceFull.IsCompletedSuccessfully.Should().BeTrue();

        for (var i = 0; i < 299; i++)
        {
            await _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "GetTour",
                SourceCapabilities.TourDetails,
                (a, ct) => a.GetTourAsync(new SourceOfferRef("t1"), ct),
                CancellationToken.None);
        }

        var searchFull = _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "GetTour",
            SourceCapabilities.TourDetails,
            (a, ct) => a.GetTourAsync(new SourceOfferRef("t1"), ct),
            CancellationToken.None);
        await Task.Delay(50);
        searchFull.IsCompleted.Should().BeFalse();

        _kit.Clock.Advance(TimeSpan.FromMinutes(1));
        await searchFull;

        var dictionary = _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "GetDictionary",
            SourceCapabilities.Dictionaries,
            (a, ct) => a.GetDictionaryAsync(DictionaryKind.Countries, null, ct),
            CancellationToken.None);
        await dictionary;
        dictionary.IsCompletedSuccessfully.Should().BeTrue();
    }

    [Fact]
    public async Task Tk24_DemoAggregator_DoesNotUseTourvisorWindows()
    {
        await _kit.ResetAsync();
        var tasks = Enumerable.Range(0, 4).Select(_ =>
            _kit.Host.ExecuteAsync(_kit.DemoId, BudgetShareKind.Visitors, "CheckHealth",
                SourceCapabilities.None, (a, ct) => a.CheckHealthAsync(ct), CancellationToken.None)).ToArray();

        await HostWait.UntilAsync(() => _kit.Demo.Calls >= 2);
        await Task.Delay(80);
        _kit.Demo.Calls.Should().Be(2);
        await HostWait.PumpUntilAsync(_kit.Clock, Task.WhenAll(tasks), TimeSpan.FromSeconds(5));
        _kit.Demo.Calls.Should().Be(4);
    }

    [Fact]
    public async Task ExtraStarts_AfterSuccessfulSearch_KeepResultAndChargePerformedStarts()
    {
        await _kit.ResetAsync();
        await SeedVisitorUsedAsync(1799);
        _kit.Tourvisor.EstimateStarts = 1;
        _kit.Tourvisor.ActualStarts = 3;
        var query = SearchQuery();

        var handle = await _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "StartSearch",
            SourceCapabilities.OnlineSearch, (a, ct) => a.StartSearchAsync(query, ct), CancellationToken.None, 1);

        handle.SourceSearchId.Should().Be("tv-search");
        _kit.Tourvisor.SearchStarts.Should().Be(3);
        (await VisitorUsedAsync()).Should().Be(1802);
    }

    [Fact]
    public async Task ExtraStarts_AfterFailedSearch_KeepOriginalFailureAndChargePerformedStarts()
    {
        await _kit.ResetAsync();
        await SeedVisitorUsedAsync(1799);
        _kit.Tourvisor.EstimateStarts = 1;
        _kit.Tourvisor.ActualStarts = 3;
        _kit.Tourvisor.FailNextStart = true;
        var query = SearchQuery();

        var call = async () => await _kit.Host.ExecuteAsync(_kit.TourvisorId, BudgetShareKind.Visitors, "StartSearch",
            SourceCapabilities.OnlineSearch, (a, ct) => a.StartSearchAsync(query, ct), CancellationToken.None, 1);

        await call.Should().ThrowAsync<SourceUnavailableException>();
        _kit.Tourvisor.SearchStarts.Should().Be(3);
        (await VisitorUsedAsync()).Should().Be(1802);
    }

    private static SourceSearchQuery SearchQuery() =>
        new("MOW", "TR", [], [], new DateOnly(2026, 3, 24), new DateOnly(2026, 3, 31), 7, 10, 2, [], ["AI"], 3);

    private Task SeedVisitorUsedAsync(int used) =>
        _kit.WithDbAsync(async db =>
        {
            db.SourceBudgetDays.Add(new SourceBudgetDay
            {
                SourceId = _kit.TourvisorId,
                Day = new DateOnly(2026, 3, 10),
                Share = BudgetShareNames.Visitors,
                Used = used
            });
            await db.SaveChangesAsync();
            return 0;
        });

    private Task<int> VisitorUsedAsync() =>
        _kit.WithDbAsync(async db =>
            await db.SourceBudgetDays
                .Where(x => x.SourceId == _kit.TourvisorId && x.Share == BudgetShareNames.Visitors)
                .SumAsync(x => x.Used));
}
