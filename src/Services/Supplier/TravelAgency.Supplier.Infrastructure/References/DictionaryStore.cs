using Microsoft.EntityFrameworkCore;
using TravelAgency.Supplier.Application.Dictionaries;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.References;

public sealed class DictionaryStore(SupplierDbContext db) : IDictionaryStore
{
    public async Task<IReadOnlyList<DictionaryItemDto>> GetAsync(string kind, CancellationToken cancellationToken)
        => kind switch
        {
            PublicDictionaryKinds.Countries => await db.Countries.AsNoTracking()
                .OrderBy(c => c.Name)
                .Select(c => new DictionaryItemDto(c.Id, c.Name, null))
                .ToListAsync(cancellationToken),
            PublicDictionaryKinds.Resorts => await db.Resorts.AsNoTracking()
                .OrderBy(r => r.Name)
                .Select(r => new DictionaryItemDto(r.Id, r.Name, r.CountryId))
                .ToListAsync(cancellationToken),
            PublicDictionaryKinds.DepartureCities => await db.DepartureCities.AsNoTracking()
                .OrderBy(c => c.Name)
                .Select(c => new DictionaryItemDto(c.Id, c.Name, null))
                .ToListAsync(cancellationToken),
            PublicDictionaryKinds.Meals => await db.MealTypes.AsNoTracking()
                .OrderBy(m => m.Code)
                .Select(m => new DictionaryItemDto(m.Id, m.Name, null))
                .ToListAsync(cancellationToken),
            _ => []
        };
}
