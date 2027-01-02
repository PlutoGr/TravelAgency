using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Application.PriceFrom;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.PriceFrom;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.PriceFrom;

public sealed class PriceFromCollector(
    IServiceScopeFactory scopes,
    IServiceProvider services,
    ISourceRegistry registry,
    IPriceFromWriter writer,
    TimeProvider clock,
    IOptions<SourceHostOptions> options,
    ILogger<PriceFromCollector> logger) : IPriceFromCollector
{
    private ISourceHost Host => services.GetRequiredService<ISourceHost>();

    public Task<PriceFromCollectResult> CollectPriceFromAsync(Guid sourceId, CancellationToken cancellationToken)
        => CollectAsync(sourceId, hotOffers: false, cancellationToken);

    public Task<PriceFromCollectResult> CollectHotOffersAsync(Guid sourceId, CancellationToken cancellationToken)
        => CollectAsync(sourceId, hotOffers: true, cancellationToken);

    private async Task<PriceFromCollectResult> CollectAsync(Guid sourceId, bool hotOffers, CancellationToken cancellationToken)
    {
        var source = await LoadSourceAsync(sourceId, cancellationToken);
        var adapter = registry.FindAdapter(source.AdapterType)
            ?? throw new SourceContractException($"Переходник {source.AdapterType} не зарегистрирован.");

        if (hotOffers)
        {
            if (!adapter.Capabilities.HasFlag(SourceCapabilities.HotOffers))
                throw new NotSupportedException($"Источник {source.Code} не умеет {SourceCapabilities.HotOffers}.");
        }
        else if (!adapter.Capabilities.HasFlag(SourceCapabilities.PriceList)
                 && !adapter.Capabilities.HasFlag(SourceCapabilities.OnlineSearch))
        {
            throw new NotSupportedException("Источник не умеет собирать слепки.");
        }

        var today = BudgetCalendar.LocalDay(clock, source.BudgetTimezone);
        var directions = await LoadDirectionsAsync(sourceId, today, cancellationToken);
        var itemsIn = 0;
        var upserted = 0;
        var requests = 0;
        var day = BudgetCalendar.LocalDay(clock, source.BudgetTimezone);

        for (var i = 0; i < directions.Count; i++)
        {
            var direction = await ReloadCollectableAsync(directions[i].Id, sourceId, today, cancellationToken);
            if (direction is null)
                continue;
            try
            {
                var collected = hotOffers
                    ? await CollectHotDirectionAsync(source, direction, today, day, cancellationToken)
                    : adapter.Capabilities.HasFlag(SourceCapabilities.PriceList)
                        ? await CollectPriceListDirectionAsync(source, direction, today, day, cancellationToken)
                        : await CollectSearchDirectionAsync(source, direction, today, day, cancellationToken);
                itemsIn += collected.ItemsIn;
                upserted += collected.ItemsUpserted;
                requests += collected.RequestsUsed;
                await MarkWaitingAsync(direction.Id, source.Id, day, waiting: false, cancellationToken);
            }
            catch (SourceBudgetExceededException)
            {
                for (var rest = i; rest < directions.Count; rest++)
                {
                    var pending = await ReloadCollectableAsync(directions[rest].Id, sourceId, today, cancellationToken);
                    if (pending is not null)
                        await MarkWaitingAsync(pending.Id, source.Id, day, waiting: true, cancellationToken);
                }
                logger.LogInformation(
                    "Фоновый сбор источника {Source} остановлен: доля бюджета исчерпана на направлении {Direction}",
                    source.Code, direction.Id);
                throw;
            }
        }

        return new PriceFromCollectResult(itemsIn, upserted, requests);
    }

    private async Task<PriceFromCollectResult> CollectPriceListDirectionAsync(
        Source source, ShowcaseDirection direction, DateOnly today, DateOnly day, CancellationToken cancellationToken)
    {
        var window = ClipWindow(direction, today);
        if (window is null)
            return new PriceFromCollectResult(0, 0, 0);

        var codes = await MapDirectionAsync(source.Id, direction, cancellationToken);
        if (codes is null)
            return new PriceFromCollectResult(0, 0, 0);

        var itemsIn = 0;
        var upserted = 0;
        var requests = 0;
        string? cursor = null;
        do
        {
            var page = await CallAsync(source.Id, direction.Id, day, "GetPriceList", SourceCapabilities.PriceList,
                (a, ct) => a.GetPriceListAsync(
                    new PriceListScope(codes.CityCode, codes.CountryCode, window.Value.From, window.Value.To), cursor, ct),
                cancellationToken);
            requests++;
            itemsIn += page.Offers.Count;
            upserted += await SaveOffersAsync(source.Id, direction, window.Value, page.Offers, cancellationToken);
            cursor = page.NextCursor;
        } while (!string.IsNullOrEmpty(cursor));

        return new PriceFromCollectResult(itemsIn, upserted, requests);
    }

    private async Task<PriceFromCollectResult> CollectSearchDirectionAsync(
        Source source, ShowcaseDirection direction, DateOnly today, DateOnly day, CancellationToken cancellationToken)
    {
        var window = ClipWindow(direction, today);
        if (window is null)
            return new PriceFromCollectResult(0, 0, 0);

        var codes = await MapDirectionAsync(source.Id, direction, cancellationToken);
        if (codes is null)
            return new PriceFromCollectResult(0, 0, 0);

        var adapter = registry.FindAdapter(source.AdapterType)
            ?? throw new SourceContractException($"Переходник {source.AdapterType} не зарегистрирован.");
        var itemsIn = 0;
        var upserted = 0;
        var requests = 0;
        foreach (var slice in WeekSlices(window.Value.From, window.Value.To))
        {
            var query = new SourceSearchQuery(
                codes.CityCode, codes.CountryCode, codes.ResortCodes, codes.HotelCodes,
                slice.From, slice.To, 6, 14, 2, [], [], null);
            var handle = await CallAsync(source.Id, direction.Id, day, "StartSearch", SourceCapabilities.OnlineSearch,
                (a, ct) => a.StartSearchAsync(query, ct), cancellationToken, adapter.EstimateSearchStarts(query));
            requests++;
            var deadline = clock.GetUtcNow().AddSeconds(options.Value.SearchTimeoutSeconds);
            var completed = false;
            while (clock.GetUtcNow() < deadline)
            {
                var poll = await CallAsync(source.Id, direction.Id, day, "PollSearch", SourceCapabilities.OnlineSearch,
                    (a, ct) => a.PollSearchAsync(handle, ct), cancellationToken);
                requests++;
                itemsIn += poll.Offers.Count;
                upserted += await SaveOffersAsync(source.Id, direction, window.Value, poll.Offers, cancellationToken);
                if (poll.Completed)
                {
                    completed = true;
                    break;
                }

                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }

            if (!completed)
                logger.LogWarning("Фоновый поиск источника {Source} не завершился вовремя; сохранены полученные предложения", source.Code);
        }

        return new PriceFromCollectResult(itemsIn, upserted, requests);
    }

    private async Task<PriceFromCollectResult> CollectHotDirectionAsync(
        Source source, ShowcaseDirection direction, DateOnly today, DateOnly day, CancellationToken cancellationToken)
    {
        var window = ClipWindow(direction, today);
        if (window is null)
            return new PriceFromCollectResult(0, 0, 0);

        var codes = await MapDirectionAsync(source.Id, direction, cancellationToken);
        if (codes is null)
            return new PriceFromCollectResult(0, 0, 0);

        var page = await CallAsync(source.Id, direction.Id, day, "GetHotOffers", SourceCapabilities.HotOffers,
            (a, ct) => a.GetHotOffersAsync(new HotOfferScope(codes.CityCode, codes.CountryCode), ct),
            cancellationToken);
        var upserted = await SaveOffersAsync(source.Id, direction, window.Value, page.Offers, cancellationToken);
        return new PriceFromCollectResult(page.Offers.Count, upserted, 1);
    }

    private async Task<T> CallAsync<T>(
        Guid sourceId,
        Guid directionId,
        DateOnly day,
        string method,
        SourceCapabilities capability,
        Func<ISourceAdapter, CancellationToken, Task<T>> call,
        CancellationToken cancellationToken,
        int reservedStarts = 1)
    {
        var result = await Host.ExecuteAsync(sourceId, BudgetShareKind.Background, method, capability, call, cancellationToken, reservedStarts);
        await AddSpendAsync(directionId, sourceId, day, 1, cancellationToken);
        return result;
    }

    private async Task<int> SaveOffersAsync(
        Guid sourceId,
        ShowcaseDirection direction,
        (DateOnly From, DateOnly To) window,
        IReadOnlyList<SourceOffer> offers,
        CancellationToken cancellationToken)
    {
        if (offers.Count == 0)
            return 0;

        var filtered = offers.Where(o => o.DepartureDate >= window.From && o.DepartureDate <= window.To).ToList();
        if (direction.ResortId is { } resortId)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            var codes = filtered.Select(o => o.HotelCode).Distinct().ToArray();
            var maps = await db.HotelMappings.AsNoTracking()
                .Where(m => m.SourceId == sourceId && m.HotelId != null && codes.Contains(m.SourceHotelCode))
                .ToListAsync(cancellationToken);
            var hotelIds = maps.Select(m => m.HotelId!.Value).Distinct().ToArray();
            var hotels = await db.Hotels.AsNoTracking()
                .Where(h => hotelIds.Contains(h.Id))
                .ToDictionaryAsync(h => h.Id, cancellationToken);
            var allowed = maps
                .Where(m => hotels.TryGetValue(m.HotelId!.Value, out var hotel) && hotel.ResortId == resortId)
                .Select(m => m.SourceHotelCode)
                .ToHashSet(StringComparer.Ordinal);
            filtered = filtered.Where(o => allowed.Contains(o.HotelCode)).ToList();
        }

        var inputs = filtered.Select(o => new PriceFromOfferInput(
            sourceId,
            direction.DepartureCityId,
            o.HotelCode,
            o.OperatorCode,
            o.MealCode,
            o.SourceOfferRef,
            o.DepartureDate,
            o.Nights,
            o.Adults,
            o.ChildAges,
            o.Price,
            o.Currency,
            o.PriceRub)).ToList();
        return await writer.UpsertOffersAsync(inputs, cancellationToken);
    }

    private async Task<List<ShowcaseDirection>> LoadDirectionsAsync(Guid sourceId, DateOnly today, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.ShowcaseDirections.AsNoTracking()
            .Where(d => d.Enabled
                        && (d.SourceId == null || d.SourceId == sourceId)
                        && (d.ValidUntil == null || d.ValidUntil >= today))
            .OrderBy(d => d.Position)
            .ThenBy(d => d.Id)
            .ToListAsync(ct);
    }

    private async Task<ShowcaseDirection?> ReloadCollectableAsync(
        Guid directionId, Guid sourceId, DateOnly today, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var direction = await db.ShowcaseDirections.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == directionId, ct);
        if (direction is null
            || !direction.Enabled
            || (direction.SourceId != null && direction.SourceId != sourceId)
            || (direction.ValidUntil != null && direction.ValidUntil < today))
        {
            return null;
        }

        return direction;
    }

    private async Task<MappedDirection?> MapDirectionAsync(Guid sourceId, ShowcaseDirection direction, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var country = await SourceCodeAsync(db, sourceId, DictionaryMapKinds.Country, direction.CountryId, ct);
        var city = await SourceCodeAsync(db, sourceId, DictionaryMapKinds.DepartureCity, direction.DepartureCityId, ct);
        if (country is null || city is null)
            return null;

        var resorts = new List<string>();
        var hotels = new List<string>();
        if (direction.ResortId is { } resortId)
        {
            var resort = await SourceCodeAsync(db, sourceId, DictionaryMapKinds.Resort, resortId, ct);
            if (resort is null)
                return null;
            resorts.Add(resort);
            var hotelIds = await db.Hotels.AsNoTracking()
                .Where(h => h.ResortId == resortId)
                .Select(h => h.Id)
                .ToListAsync(ct);
            hotels = await db.HotelMappings.AsNoTracking()
                .Where(m => m.SourceId == sourceId && m.HotelId != null && hotelIds.Contains(m.HotelId.Value))
                .Select(m => m.SourceHotelCode)
                .ToListAsync(ct);
        }

        return new MappedDirection(city, country, resorts, hotels);
    }

    private static async Task<string?> SourceCodeAsync(
        SupplierDbContext db, Guid sourceId, string kind, Guid targetId, CancellationToken ct)
        => await db.SourceDictionaryMaps.AsNoTracking()
            .Where(m => m.SourceId == sourceId && m.Kind == kind && m.TargetId == targetId
                        && (m.State == MappingStates.Auto || m.State == MappingStates.Confirmed))
            .Select(m => m.SourceCode)
            .FirstOrDefaultAsync(ct);

    private static (DateOnly From, DateOnly To)? ClipWindow(ShowcaseDirection direction, DateOnly today)
    {
        var from = direction.DepartureFrom > today ? direction.DepartureFrom : today;
        var to = direction.DepartureTo;
        return from > to ? null : (from, to);
    }

    private static List<(DateOnly From, DateOnly To)> WeekSlices(DateOnly from, DateOnly to)
    {
        var slices = new List<(DateOnly From, DateOnly To)>();
        var cursor = from;
        while (cursor <= to)
        {
            var weekEnd = PriceFromRules.WeekStart(cursor).AddDays(6);
            var sliceTo = weekEnd < to ? weekEnd : to;
            slices.Add((cursor, sliceTo));
            cursor = sliceTo.AddDays(1);
        }

        return slices;
    }

    private async Task<Source> LoadSourceAsync(Guid sourceId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        return await db.Sources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sourceId, ct)
            ?? throw new NotFoundException("Источник не найден.");
    }

    private async Task AddSpendAsync(Guid directionId, Guid sourceId, DateOnly day, int requests, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO showcase_direction_days (direction_id, source_id, day, requests_used, waiting)
            VALUES ({directionId}, {sourceId}, {day}, {requests}, FALSE)
            ON CONFLICT (direction_id, source_id, day)
            DO UPDATE SET requests_used = showcase_direction_days.requests_used + {requests}
            """, ct);
    }

    private async Task MarkWaitingAsync(Guid directionId, Guid sourceId, DateOnly day, bool waiting, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO showcase_direction_days (direction_id, source_id, day, requests_used, waiting)
            VALUES ({directionId}, {sourceId}, {day}, 0, {waiting})
            ON CONFLICT (direction_id, source_id, day)
            DO UPDATE SET waiting = {waiting}
            """, ct);
    }

    private sealed record MappedDirection(
        string CityCode,
        string CountryCode,
        IReadOnlyList<string> ResortCodes,
        IReadOnlyList<string> HotelCodes);
}
