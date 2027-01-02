using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Hotels;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.Hotels;

public sealed class HotelDetailsStore(IServiceScopeFactory scopes) : IHotelDetailsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public async Task SaveAsync(Guid sourceId, string hotelCode, HotelDetails details, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var mapping = await db.HotelMappings
            .FirstOrDefaultAsync(m => m.SourceId == sourceId && m.SourceHotelCode == hotelCode, cancellationToken)
            ?? throw new InvalidOperationException("Сопоставление отеля не найдено.");

        mapping.Description = details.Description;
        mapping.DetailsLatitude = details.Latitude;
        mapping.DetailsLongitude = details.Longitude;
        mapping.RoomTypes = JsonSerializer.Serialize(details.RoomTypes, Json);

        var existing = await db.HotelMappingPhotos.Where(p => p.HotelMappingId == mapping.Id).ToListAsync(cancellationToken);
        db.HotelMappingPhotos.RemoveRange(existing);
        var position = 0;
        foreach (var url in details.PhotoUrls)
        {
            db.HotelMappingPhotos.Add(new HotelMappingPhoto
            {
                Id = Guid.NewGuid(),
                HotelMappingId = mapping.Id,
                SourceUrl = url,
                Position = position++
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<StoredHotelDetails?> GetAsync(Guid sourceId, string hotelCode, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var mapping = await db.HotelMappings.AsNoTracking()
            .FirstOrDefaultAsync(m => m.SourceId == sourceId && m.SourceHotelCode == hotelCode, cancellationToken);
        if (mapping is null)
            return null;
        var source = await db.Sources.AsNoTracking().FirstAsync(s => s.Id == sourceId, cancellationToken);
        return await ToStoredAsync(db, mapping, source.Priority, cancellationToken);
    }

    public async Task<StoredHotelDetails?> SelectForHotelAsync(Guid hotelId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var rows = await (
            from mapping in db.HotelMappings.AsNoTracking()
            join source in db.Sources.AsNoTracking() on mapping.SourceId equals source.Id
            where mapping.HotelId == hotelId && source.Enabled
            orderby source.Priority, source.Code
            select new { mapping, source.Priority }
        ).ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            var stored = await ToStoredAsync(db, row.mapping, row.Priority, cancellationToken);
            if (stored.Description is not null || stored.RoomTypes.Count > 0 || stored.PhotoUrls.Count > 0)
                return stored;
        }

        return null;
    }

    private static async Task<StoredHotelDetails> ToStoredAsync(
        SupplierDbContext db, HotelMapping mapping, int priority, CancellationToken ct)
    {
        var photos = await db.HotelMappingPhotos.AsNoTracking()
            .Where(p => p.HotelMappingId == mapping.Id)
            .OrderBy(p => p.Position)
            .Select(p => p.SourceUrl)
            .ToListAsync(ct);
        var rooms = string.IsNullOrWhiteSpace(mapping.RoomTypes)
            ? []
            : JsonSerializer.Deserialize<List<HotelRoomType>>(mapping.RoomTypes, Json) ?? [];
        return new StoredHotelDetails(
            mapping.SourceId, priority, mapping.Description, mapping.DetailsLatitude, mapping.DetailsLongitude,
            rooms, photos);
    }
}
