using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.PriceFrom;
using TravelAgency.Supplier.Domain.PriceFrom;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.PriceFrom;

public sealed class PriceFromWriter(IServiceScopeFactory scopes, TimeProvider clock) : IPriceFromWriter
{
    public async Task<int> UpsertOffersAsync(IReadOnlyList<PriceFromOfferInput> offers, CancellationToken cancellationToken)
    {
        if (offers.Count == 0)
            return 0;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var sourceIds = offers.Select(o => o.SourceId).Distinct().ToArray();
        var hotelCodes = offers.Select(o => o.HotelCode).Distinct().ToArray();
        var operatorCodes = offers.Select(o => o.OperatorCode).Distinct().ToArray();

        var hotelMaps = await db.HotelMappings.AsNoTracking()
            .Where(m => sourceIds.Contains(m.SourceId) && m.HotelId != null && hotelCodes.Contains(m.SourceHotelCode))
            .ToListAsync(cancellationToken);
        var hotelMap = hotelMaps.ToDictionary(m => (m.SourceId, m.SourceHotelCode), m => m.HotelId!.Value);

        var operatorMaps = await db.SourceDictionaryMaps.AsNoTracking()
            .Where(m => sourceIds.Contains(m.SourceId)
                        && m.Kind == DictionaryMapKinds.Operator
                        && m.TargetId != null
                        && operatorCodes.Contains(m.SourceCode)
                        && (m.State == MappingStates.Auto || m.State == MappingStates.Confirmed))
            .ToListAsync(cancellationToken);
        var operatorMap = operatorMaps
            .GroupBy(m => (m.SourceId, m.SourceCode))
            .ToDictionary(g => g.Key, g => g.First().TargetId!.Value);

        var mealMaps = await db.SourceDictionaryMaps.AsNoTracking()
            .Where(m => sourceIds.Contains(m.SourceId) && m.Kind == DictionaryMapKinds.Meal && m.TargetId != null)
            .ToListAsync(cancellationToken);
        var meals = await db.MealTypes.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.Code, cancellationToken);

        var now = clock.GetUtcNow();
        var best = new Dictionary<(Guid Hotel, Guid City, DateOnly Week, int Bucket), PriceFromWrite>();
        foreach (var offer in offers)
        {
            if (!PriceFromRules.IsTwoAdultsWithoutChildren(offer.Adults, offer.ChildAges))
                continue;
            var bucket = PriceFromRules.NightsBucket(offer.Nights);
            if (bucket is null)
                continue;
            var price = PriceFromRules.RublePrice(offer.Price, offer.Currency, offer.PriceRub);
            if (price is null)
                continue;
            if (!hotelMap.TryGetValue((offer.SourceId, offer.HotelCode), out var hotelId))
                continue;
            if (!operatorMap.TryGetValue((offer.SourceId, offer.OperatorCode), out var operatorId))
                continue;

            var mealCode = ResolveMeal(offer, mealMaps, meals);
            var week = PriceFromRules.WeekStart(offer.DepartureDate);
            var key = (hotelId, offer.DepartureCityId, week, bucket.Value);
            var row = new PriceFromWrite(
                hotelId, offer.DepartureCityId, week, bucket.Value, price.Value, mealCode,
                operatorId, offer.SourceId, offer.OfferRef, now);
            if (!best.TryGetValue(key, out var current) || row.PriceRub < current.PriceRub)
                best[key] = row;
        }

        return await UpsertCoreAsync(db, best.Values.ToList(), cancellationToken);
    }

    public async Task<int> UpsertAsync(IReadOnlyList<PriceFromWrite> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
            return 0;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var best = rows
            .GroupBy(r => (r.HotelId, r.DepartureCityId, r.WeekStart, r.NightsBucket))
            .Select(g => g.OrderBy(r => r.PriceRub).ThenBy(r => r.OfferRef, StringComparer.Ordinal).First())
            .ToList();
        return await UpsertCoreAsync(db, best, cancellationToken);
    }

    private async Task<int> UpsertCoreAsync(
        SupplierDbContext db, IReadOnlyList<PriceFromWrite> rows, CancellationToken cancellationToken)
    {
        var written = 0;
        var now = clock.GetUtcNow();
        var ordered = rows
            .Where(r => r.OperatorId != Guid.Empty)
            .OrderBy(r => r.HotelId)
            .ThenBy(r => r.DepartureCityId)
            .ThenBy(r => r.WeekStart)
            .ThenBy(r => r.NightsBucket);
        foreach (var chunk in ordered.Chunk(500))
        {
            var payload = JsonSerializer.Serialize(chunk.Select(row => new
            {
                hotel_id = row.HotelId,
                departure_city_id = row.DepartureCityId,
                week_start = row.WeekStart,
                nights_bucket = row.NightsBucket,
                price_rub = row.PriceRub,
                meal_code = row.MealCode,
                operator_id = row.OperatorId,
                source_id = row.SourceId,
                offer_ref = row.OfferRef,
                received_at = row.ReceivedAt,
                expires_at = row.ReceivedAt.Add(PriceFromRules.Lifetime)
            }));
            written += await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO price_from (
                    hotel_id, departure_city_id, week_start, nights_bucket,
                    price_rub, meal_code, operator_id, source_id, offer_ref, received_at, expires_at)
                SELECT hotel_id, departure_city_id, week_start, nights_bucket,
                       price_rub, meal_code, operator_id, source_id, offer_ref, received_at, expires_at
                FROM jsonb_to_recordset(CAST({payload} AS jsonb)) AS x(
                    hotel_id uuid, departure_city_id uuid, week_start date, nights_bucket integer,
                    price_rub numeric, meal_code text, operator_id uuid, source_id uuid,
                    offer_ref text, received_at timestamptz, expires_at timestamptz)
                ORDER BY hotel_id, departure_city_id, week_start, nights_bucket
                ON CONFLICT (hotel_id, departure_city_id, week_start, nights_bucket)
                DO UPDATE SET
                    price_rub = EXCLUDED.price_rub,
                    meal_code = EXCLUDED.meal_code,
                    operator_id = EXCLUDED.operator_id,
                    source_id = EXCLUDED.source_id,
                    offer_ref = EXCLUDED.offer_ref,
                    received_at = EXCLUDED.received_at,
                    expires_at = EXCLUDED.expires_at
                WHERE price_from.expires_at <= {now}
                   OR EXCLUDED.price_rub < price_from.price_rub
                """, cancellationToken);
        }

        return written;
    }

    private static string ResolveMeal(
        PriceFromOfferInput offer,
        List<Domain.Entities.SourceDictionaryMap> mealMaps,
        Dictionary<Guid, string> meals)
    {
        var map = mealMaps.FirstOrDefault(m => m.SourceId == offer.SourceId && m.SourceCode == offer.MealCode);
        if (map?.TargetId is { } target && meals.TryGetValue(target, out var code))
            return code;
        return meals.Values.FirstOrDefault(m => string.Equals(m, offer.MealCode, StringComparison.OrdinalIgnoreCase))
            ?? MealCodes.Other;
    }

}
