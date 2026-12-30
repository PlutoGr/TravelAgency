using TravelAgency.Supplier.Domain.Entities;

namespace TravelAgency.Supplier.Domain.Search;

/// <summary>Выбор одного предложения среди одинаковых ключей склейки: свежий ответ с меньшим приоритетом.</summary>
public static class OfferChoice
{
    public static SearchOffer Pick(
        IReadOnlyList<SearchOffer> sameMerge,
        IReadOnlyDictionary<Guid, int> priorities,
        DateTimeOffset now,
        TimeSpan freshness)
    {
        if (sameMerge.Count == 0)
            throw new ArgumentException("Нет предложений для выбора.", nameof(sameMerge));

        var fresh = sameMerge.Where(o => IsFresh(o, now, freshness)).ToList();
        var pool = fresh.Count > 0 ? fresh : sameMerge.ToList();
        return pool
            .OrderBy(o => priorities.GetValueOrDefault(o.SourceId, 90))
            .ThenBy(o => o.PriceRub)
            .ThenBy(o => o.OfferId)
            .First();
    }

    public static bool IsFresh(SearchOffer offer, DateTimeOffset now, TimeSpan freshness)
        => offer.ReceivedAt + freshness > now;
}
