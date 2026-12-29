using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Application.PriceFrom;
using TravelAgency.Supplier.Domain.PriceFrom;
using TravelAgency.Supplier.Infrastructure.Hosting;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.PriceFrom;

public sealed class HotelCatalog(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    SupplierMetrics metrics) : IHotelCatalog
{
    public async Task<HotelListDto> ListAsync(HotelListQuery query, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await RefreshExpiredRatioAsync(db, cancellationToken);

        var hotels = db.Hotels.AsNoTracking().Where(h => h.CountryId == query.CountryId);
        if (query.ResortId is { } resortId)
            hotels = hotels.Where(h => h.ResortId == resortId);
        if (query.Stars is { } stars)
            hotels = hotels.Where(h => h.Stars == stars);

        var total = await hotels.CountAsync(cancellationToken);
        var page = await hotels
            .OrderBy(h => h.Name)
            .ThenBy(h => h.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(h => new { h.Id, h.Name, h.ResortId, h.Stars })
            .ToListAsync(cancellationToken);

        var resortIds = page.Select(h => h.ResortId).Distinct().ToArray();
        var resorts = await db.Resorts.AsNoTracking()
            .Where(r => resortIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);

        var hotelIds = page.Select(h => h.Id).ToArray();
        var now = clock.GetUtcNow();
        var week = query.WeekFrom is { } weekFrom ? PriceFromRules.WeekStart(weekFrom) : (DateOnly?)null;
        var snapshots = await db.PriceFromSnapshots.AsNoTracking()
            .Where(s => hotelIds.Contains(s.HotelId)
                        && s.DepartureCityId == query.DepartureCityId
                        && s.ExpiresAt > now
                        && (week == null || s.WeekStart == week)
                        && (query.NightsBucket == null || s.NightsBucket == query.NightsBucket))
            .ToListAsync(cancellationToken);

        var meals = await MealNamesAsync(db, cancellationToken);
        var best = snapshots
            .GroupBy(s => s.HotelId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(s => s.PriceRub).ThenBy(s => s.WeekStart).ThenBy(s => s.NightsBucket).First());

        var items = page.Select(h =>
        {
            PriceFromPublicDto? price = null;
            if (best.TryGetValue(h.Id, out var snap))
            {
                price = new PriceFromPublicDto(
                    snap.PriceRub,
                    MealName(meals, snap.MealCode),
                    snap.WeekStart,
                    snap.NightsBucket,
                    snap.ReceivedAt);
            }

            resorts.TryGetValue(h.ResortId, out var resortName);
            return new HotelListItemDto(h.Id, h.Name, resortName ?? string.Empty, h.Stars, price);
        }).ToList();

        return new HotelListDto(items, total, query.Page, query.PageSize);
    }

    public async Task<HotelCardDto> GetAsync(Guid hotelId, Guid? departureCityId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        await RefreshExpiredRatioAsync(db, cancellationToken);

        var hotel = await db.Hotels.AsNoTracking().FirstOrDefaultAsync(h => h.Id == hotelId, cancellationToken)
            ?? throw new NotFoundException("Отель не найден.");
        var country = await db.Countries.AsNoTracking().Where(c => c.Id == hotel.CountryId).Select(c => c.Name)
            .FirstAsync(cancellationToken);
        var resort = await db.Resorts.AsNoTracking().Where(r => r.Id == hotel.ResortId).Select(r => r.Name)
            .FirstAsync(cancellationToken);

        var now = clock.GetUtcNow();
        var snapshots = await db.PriceFromSnapshots.AsNoTracking()
            .Where(s => s.HotelId == hotelId
                        && s.ExpiresAt > now
                        && (departureCityId == null || s.DepartureCityId == departureCityId))
            .OrderBy(s => s.WeekStart)
            .ThenBy(s => s.DepartureCityId)
            .ThenBy(s => s.NightsBucket)
            .ToListAsync(cancellationToken);

        var meals = await MealNamesAsync(db, cancellationToken);
        var weeks = snapshots.Select(s => new HotelWeekPriceDto(
            s.WeekStart,
            s.DepartureCityId,
            s.NightsBucket,
            s.PriceRub,
            MealName(meals, s.MealCode),
            s.ReceivedAt)).ToList();

        return new HotelCardDto(hotel.Id, hotel.Name, country, resort, hotel.Stars, weeks);
    }

    private async Task RefreshExpiredRatioAsync(SupplierDbContext db, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var total = await db.PriceFromSnapshots.CountAsync(cancellationToken);
        var expired = total == 0
            ? 0
            : await db.PriceFromSnapshots.CountAsync(s => s.ExpiresAt <= now, cancellationToken);
        metrics.SetPriceFromExpiredRatio(total == 0 ? 0 : (double)expired / total);
    }

    private static async Task<Dictionary<string, string>> MealNamesAsync(SupplierDbContext db, CancellationToken ct)
        => await db.MealTypes.AsNoTracking().ToDictionaryAsync(m => m.Code, m => m.Name, StringComparer.OrdinalIgnoreCase, ct);

    private static string MealName(Dictionary<string, string> meals, string code)
        => meals.TryGetValue(code, out var name) ? name : code;
}
