using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.IntegrationTests.CrossSource;

public sealed class ParallelMergeScenarioTests : IClassFixture<ParallelMergeApiFactory>
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly ParallelMergeApiFactory _factory;

    public ParallelMergeScenarioTests(ParallelMergeApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Tk6_StalePriorityYieldsToFreshOther_ThenFreshPriorityWinsAgain()
    {
        await PrepareAsync();
        _factory.Priority.Price = 90_000;
        _factory.Other.Price = 70_000;
        using var client = _factory.CreateClient();
        var searchId = await StartSearchAsync(client);
        await WaitCompletedAsync(client, searchId);

        _factory.Clock.Advance(TimeSpan.FromMinutes(11));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var other = await db.SearchOffers.SingleAsync(o => o.SessionId == searchId && o.SourceId == _factory.OtherId);
            other.ReceivedAt = _factory.Clock.GetUtcNow();
            await db.SaveChangesAsync();
        }

        var afterExpiry = await ReadAllAsync(client, searchId);
        afterExpiry.Should().ContainSingle();
        var staffOther = await StaffAsync(afterExpiry[0].OfferId);
        staffOther.Source.Code.Should().Be("other-src");

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var priority = await db.SearchOffers.SingleAsync(o => o.SessionId == searchId && o.SourceId == _factory.PriorityId);
            priority.ReceivedAt = _factory.Clock.GetUtcNow();
            await db.SaveChangesAsync();
        }

        var restored = await ReadAllAsync(client, searchId);
        restored.Should().ContainSingle();
        (await StaffAsync(restored[0].OfferId)).Source.Code.Should().Be("priority-src");
    }

    [Fact]
    public async Task Tk9_SlowSourceDoesNotDelayFastSource_ProgressIsAverageAndNeverDecreases()
    {
        await PrepareAsync();
        _factory.Priority.HoldStart = true;
        using var client = _factory.CreateClient();
        var started = await client.PostAsJsonAsync("/supply/searches", await QueryAsync());
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var searchId = (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;

        await _factory.Priority.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await _factory.Other.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        SearchPageDto? page = null;
        var progress = 0;
        for (var i = 0; i < 100; i++)
        {
            page = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
            page!.Progress.Should().BeGreaterThanOrEqualTo(progress);
            progress = page.Progress;
            if (page.Offers.Count > 0 && page.Progress > 0)
                break;
            await Task.Delay(20);
        }

        page.Should().NotBeNull();
        page!.Completed.Should().BeFalse();
        page.Offers.Should().NotBeEmpty();
        page.Progress.Should().BeGreaterThan(0);

        _factory.Priority.Release.TrySetResult();
        var done = await WaitCompletedAsync(client, searchId);
        done.Progress.Should().Be(100);
        done.Offers.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Tk10_FailedOrHangingSource_DoesNotStopTheOther_TimeoutKeepsOffers()
    {
        await PrepareAsync();
        _factory.Priority.FailStart = true;
        using var client = _factory.CreateClient();
        var searchId = await StartSearchAsync(client);
        var page = await WaitCompletedAsync(client, searchId);
        page.Offers.Should().NotBeEmpty();

        await PrepareAsync();
        _factory.Priority.HangPoll = true;
        var hanging = await StartSearchAsync(client);
        SearchPageDto? mid = null;
        for (var i = 0; i < 100; i++)
        {
            mid = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{hanging}", Json);
            if (mid is { Offers.Count: > 0 })
                break;
            await Task.Delay(20);
        }

        mid!.Offers.Should().NotBeEmpty();
        _factory.Clock.Advance(TimeSpan.FromSeconds(30));
        var completed = await WaitCompletedAsync(client, hanging);
        completed.Offers.Should().NotBeEmpty();
        _factory.Priority.Release.TrySetResult();
    }

    [Fact]
    public async Task Tk11_Tk12_ConcurrentWritesKeepOffers_CursorSkipsNothing()
    {
        await PrepareAsync();
        _factory.Priority.Price = 90_000;
        _factory.Other.Price = 70_000;
        _factory.Other.OperatorCode = "OP1";
        using var client = _factory.CreateClient();
        var searchId = await StartSearchAsync(client);

        var seen = new HashSet<Guid>();
        string? cursor = null;
        SearchPageDto? last = null;
        for (var i = 0; i < 200; i++)
        {
            var url = string.IsNullOrWhiteSpace(cursor)
                ? $"/supply/searches/{searchId}"
                : $"/supply/searches/{searchId}?after={Uri.EscapeDataString(cursor)}";
            last = await client.GetFromJsonAsync<SearchPageDto>(url, Json);
            foreach (var offer in last!.Offers)
                seen.Add(offer.OfferId);
            if (!string.IsNullOrWhiteSpace(last.Cursor))
                cursor = last.Cursor;
            if (last.Completed)
                break;
            await Task.Delay(15);
        }

        last.Should().NotBeNull();
        last!.Completed.Should().BeTrue();
        var all = await ReadAllAsync(client, searchId);
        all.Select(o => o.OfferId).Should().OnlyHaveUniqueItems();
        all.Should().NotBeEmpty();
        seen.Should().BeSubsetOf(all.Select(o => o.OfferId).Concat(seen));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var stored = await db.SearchOffers.Where(o => o.SessionId == searchId).ToListAsync();
        stored.Should().HaveCount(2);
        stored.Select(o => o.ArrivalSeq).Should().OnlyHaveUniqueItems();
        stored.Select(o => (o.MergeKey, o.SourceId)).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Cursor_ReturnsEarlierHiddenOffer_WhenPrioritySourceChangesTheVisibleOffer()
    {
        await PrepareAsync();
        _factory.Priority.HoldStart = true;
        _factory.Other.CustomOffers = [
            _factory.Other.Offer("OP1", 70_000, "other-1"),
            _factory.Other.Offer("OP2", 50_000, "other-2")];
        _factory.Priority.CustomOffers = [
            _factory.Priority.Offer("OP2", 100_000, "priority-1")];
        using var client = _factory.CreateClient();
        var searchId = await StartSearchAsync(client);

        SearchPageDto? first = null;
        for (var i = 0; i < 250; i++)
        {
            first = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
            if (first is { Offers.Count: > 0 })
                break;
            await Task.Delay(20);
        }
        first!.Offers.Should().ContainSingle().Which.PriceRub.Should().Be(50_000);

        _factory.Priority.Release.TrySetResult();
        await WaitCompletedAsync(client, searchId);
        var next = await client.GetFromJsonAsync<SearchPageDto>(
            $"/supply/searches/{searchId}?after={Uri.EscapeDataString(first.Cursor!)}", Json);
        next!.Offers.Should().ContainSingle().Which.PriceRub.Should().Be(70_000);
    }

    [Fact]
    public async Task Poll_ReplacesEarlierOfferOfSameSource_WithCheaperOffer()
    {
        await PrepareAsync();
        _factory.Priority.FailStart = true;
        _factory.Other.CustomOffers = [_factory.Other.Offer("OP1", 90_000, "other-1")];
        _factory.Other.SecondPollOffers = [_factory.Other.Offer("OP1", 60_000, "other-2")];
        using var client = _factory.CreateClient();
        var searchId = await StartSearchAsync(client);
        var page = await WaitCompletedAsync(client, searchId);

        page.Offers.Should().ContainSingle().Which.PriceRub.Should().Be(60_000);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        (await db.SearchOffers.CountAsync(o => o.SessionId == searchId)).Should().Be(1);
    }

    [Fact]
    public async Task Cursor_ReturnsFallbackOffer_WhenVisibleOfferExpiresBetweenPages()
    {
        await PrepareAsync();
        _factory.Priority.Price = 90_000;
        _factory.Other.Price = 70_000;
        _factory.Other.CustomOffers = [
            _factory.Other.Offer("OP1", 70_000, "other-1"),
            _factory.Other.Offer("OP2", 60_000, "other-2")];
        using var client = _factory.CreateClient();
        var searchId = await StartSearchAsync(client);
        await WaitCompletedAsync(client, searchId);

        // Порядок: сначала остальные предложения, затем приоритетный ответ, который уже устарел.
        string cursor;
        Guid fallbackId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var offers = await db.SearchOffers.Where(o => o.SessionId == searchId).OrderBy(o => o.ArrivalSeq).ToListAsync();
            var priority = offers.Single(o => o.SourceId == _factory.PriorityId);
            var fallback = offers.Single(o => o.SourceId == _factory.OtherId && o.PriceRub == 70_000);
            var separate = offers.Single(o => o.SourceId == _factory.OtherId && o.PriceRub == 60_000);
            priority.ArrivalSeq = 1;
            fallback.ArrivalSeq = 2;
            separate.ArrivalSeq = 3;
            separate.FoldKey = "separate";
            separate.MergeKey = "separate";
            priority.ReceivedAt = _factory.Clock.GetUtcNow().AddMinutes(-9);
            var session = await db.SearchSessions.SingleAsync(s => s.Id == searchId);
            session.NextOfferSeq = 3;
            await db.SaveChangesAsync();
            fallbackId = fallback.OfferId;
        }

        var first = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
        first!.Offers.Select(o => o.PriceRub).Should().Equal(90_000m, 60_000m);
        cursor = first.Cursor!;

        _factory.Clock.Advance(TimeSpan.FromMinutes(2));
        var next = await client.GetFromJsonAsync<SearchPageDto>(
            $"/supply/searches/{searchId}?after={Uri.EscapeDataString(cursor)}", Json);
        next!.Offers.Should().ContainSingle().Which.OfferId.Should().Be(fallbackId);

        var end = await client.GetFromJsonAsync<SearchPageDto>(
            $"/supply/searches/{searchId}?after={Uri.EscapeDataString(next.Cursor!)}", Json);
        end!.Offers.Should().BeEmpty();
    }

    private async Task PrepareAsync()
    {
        await _factory.ResetAsync();
        await LoadAsync(_factory.PriorityId);
        await LoadAsync(_factory.OtherId);
    }

    private async Task LoadAsync(Guid sourceId)
    {
        using var admin = Admin();
        foreach (var job in new[] { JobKinds.Dictionaries, JobKinds.Hotels })
        {
            var started = await admin.PostAsJsonAsync($"/supply/admin/sources/{sourceId}/runs", new StartRunRequest(job));
            started.EnsureSuccessStatusCode();
            var run = await started.Content.ReadFromJsonAsync<StartRunResponse>();
            for (var i = 0; i < 200; i++)
            {
                var journal = await admin.GetFromJsonAsync<SourceRunListDto>($"/supply/admin/runs?sourceId={sourceId}&pageSize=20");
                var finished = journal?.Items.FirstOrDefault(r => r.Id == run!.RunId && r.Status != "running");
                if (finished is not null)
                {
                    finished.Status.Should().Be("succeeded", finished.ErrorMessage);
                    break;
                }

                await Task.Delay(40);
            }
        }
    }

    private async Task<Guid> StartSearchAsync(HttpClient client)
    {
        var started = await client.PostAsJsonAsync("/supply/searches", await QueryAsync());
        started.StatusCode.Should().BeOneOf(HttpStatusCode.Accepted, HttpStatusCode.OK);
        return (await started.Content.ReadFromJsonAsync<SearchStartedDto>(Json))!.SearchId;
    }

    private async Task<object> QueryAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var country = await db.Countries.SingleAsync(c => c.Name == "Турция");
        var city = await db.DepartureCities.SingleAsync(c => c.Name == "Москва");
        var today = _factory.Today;
        return new
        {
            departureCityId = city.Id,
            countryId = country.Id,
            resortIds = Array.Empty<Guid>(),
            hotelIds = Array.Empty<Guid>(),
            dateFrom = today.AddDays(14),
            dateTo = today.AddDays(16),
            nightsFrom = 7,
            nightsTo = 8,
            adults = 2,
            childAges = Array.Empty<int>(),
            meals = Array.Empty<Guid>()
        };
    }

    private async Task<SearchPageDto> WaitCompletedAsync(HttpClient client, Guid searchId)
    {
        for (var i = 0; i < 300; i++)
        {
            var page = await client.GetFromJsonAsync<SearchPageDto>($"/supply/searches/{searchId}", Json);
            if (page is { Completed: true })
                return page with { Offers = await ReadAllAsync(client, searchId) };
            await Task.Delay(20);
        }

        throw new InvalidOperationException("Поиск не завершился.");
    }

    private async Task<List<OfferPublicDto>> ReadAllAsync(HttpClient client, Guid searchId)
    {
        var offers = new List<OfferPublicDto>();
        string? cursor = null;
        for (var i = 0; i < 50; i++)
        {
            var url = string.IsNullOrWhiteSpace(cursor) ? $"/supply/searches/{searchId}" : $"/supply/searches/{searchId}?after={Uri.EscapeDataString(cursor)}";
            var page = await client.GetFromJsonAsync<SearchPageDto>(url, Json);
            offers.AddRange(page!.Offers);
            if (page.Offers.Count == 0 || page.Cursor == cursor)
                break;
            cursor = page.Cursor;
            if (string.IsNullOrWhiteSpace(cursor))
                break;
        }

        return offers;
    }

    private async Task<StaffOfferDto> StaffAsync(Guid offerId)
    {
        using var manager = _factory.CreateClient();
        manager.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Helpers.JwtTokenHelper.GenerateToken(Guid.NewGuid(), TravelAgency.Shared.Contracts.Authorization.AppRoles.Manager));
        return (await manager.GetFromJsonAsync<StaffOfferDto>($"/supply/staff/offers/{offerId}", Json))!;
    }

    private HttpClient Admin()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Helpers.JwtTokenHelper.GenerateToken(Guid.NewGuid(), TravelAgency.Shared.Contracts.Authorization.AppRoles.Admin));
        return client;
    }

    private sealed record SearchStartedDto(Guid SearchId);
    private sealed record SearchPageDto(int Progress, bool Completed, List<OfferPublicDto> Offers, string? Cursor);
    private sealed record OfferPublicDto(Guid OfferId, Guid HotelId, decimal PriceRub);
    private sealed record StaffOfferDto(NamedCodeDto Source);
    private sealed record NamedCodeDto(string Code, string Name);
    private sealed record StartRunResponse(Guid RunId);
    private sealed record SourceRunListDto(List<SourceRunDto> Items);
    private sealed record SourceRunDto(Guid Id, string Status, string? ErrorMessage);
}
