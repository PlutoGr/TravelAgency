using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Dictionaries;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Matching;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.References;

public sealed class MappingAdminStore(SupplierDbContext db, TimeProvider clock) : IMappingAdminStore
{
    public async Task<IReadOnlyList<MappingAdminDto>> ListAsync(string? state, string? kind, CancellationToken cancellationToken)
    {
        var result = new List<MappingAdminDto>();
        var wantHotel = string.IsNullOrWhiteSpace(kind) || string.Equals(kind, "hotel", StringComparison.OrdinalIgnoreCase);
        var wantMeal = string.IsNullOrWhiteSpace(kind) || string.Equals(kind, "meal", StringComparison.OrdinalIgnoreCase);

        if (wantHotel)
        {
            var hotels = db.HotelMappings.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(state))
                hotels = hotels.Where(m => m.State == state);
            var rows = await hotels.OrderBy(m => m.SourceHotelCode).ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                string? candidateName = null;
                if (row.CandidateHotelId is { } candidateId)
                    candidateName = await db.Hotels.AsNoTracking().Where(h => h.Id == candidateId).Select(h => h.Name).FirstOrDefaultAsync(cancellationToken);

                result.Add(new MappingAdminDto(
                    row.Id, "hotel", row.State, row.SourceId, row.SourceHotelCode, ReadHotelName(row.Raw),
                    row.HotelId, row.HotelId, row.CandidateHotelId, candidateName, row.Score));
            }
        }

        if (wantMeal)
        {
            var meals = db.SourceDictionaryMaps.AsNoTracking().Where(m => m.Kind == DictionaryMapKinds.Meal);
            if (!string.IsNullOrWhiteSpace(state))
                meals = meals.Where(m => m.State == state);
            var rows = await meals.OrderBy(m => m.SourceCode).ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                string? candidateName = null;
                if (row.TargetId is { } target)
                    candidateName = await db.MealTypes.AsNoTracking().Where(m => m.Id == target).Select(m => m.Name).FirstOrDefaultAsync(cancellationToken);

                result.Add(new MappingAdminDto(
                    row.Id, "meal", row.State, row.SourceId, row.SourceCode, row.SourceName,
                    null, row.TargetId, row.TargetId, candidateName, null));
            }
        }

        return result;
    }

    public async Task<MappingAdminDto> ConfirmAsync(Guid id, Guid? targetId, Guid reviewerId, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var hotel = await LockHotelMappingAsync(id, cancellationToken);
        if (hotel is not null)
        {
            var result = await ConfirmHotelAsync(hotel, targetId, reviewerId, cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return result;
        }

        var meal = await LockMealMappingAsync(id, cancellationToken)
            ?? throw new NotFoundException("Сопоставление не найдено.");
        var mealResult = await ConfirmMealAsync(meal, targetId, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return mealResult;
    }

    public async Task<MappingAdminDto> RejectAsync(Guid id, Guid reviewerId, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var hotel = await LockHotelMappingAsync(id, cancellationToken);
        if (hotel is not null)
        {
            var result = await RejectHotelAsync(hotel, reviewerId, cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return result;
        }

        var meal = await LockMealMappingAsync(id, cancellationToken)
            ?? throw new NotFoundException("Сопоставление не найдено.");
        if (meal.State != MappingStates.Pending)
            throw new ConflictException("Сопоставление уже рассмотрено.");

        var other = await db.MealTypes.SingleAsync(m => m.Code == MealCodes.Other, cancellationToken);
        meal.TargetId = other.Id;
        meal.State = MappingStates.Rejected;
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return (await ListAsync(null, "meal", cancellationToken)).Single(m => m.Id == id);
    }

    private Task<HotelMapping?> LockHotelMappingAsync(Guid id, CancellationToken cancellationToken)
        => db.HotelMappings
            .FromSqlInterpolated($"SELECT * FROM hotel_mappings WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    private Task<SourceDictionaryMap?> LockMealMappingAsync(Guid id, CancellationToken cancellationToken)
        => db.SourceDictionaryMaps
            .FromSqlInterpolated($"SELECT * FROM source_dictionary_map WHERE id = {id} AND kind = {DictionaryMapKinds.Meal} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<MappingAdminDto> ConfirmHotelAsync(
        HotelMapping mapping, Guid? targetId, Guid reviewerId, CancellationToken cancellationToken)
    {
        if (mapping.State != MappingStates.Pending)
            throw new ConflictException("Сопоставление уже рассмотрено.");

        var chosen = targetId ?? mapping.CandidateHotelId
            ?? throw new AppValidationException("Не указан отель для подтверждения.");
        if (!await db.Hotels.AnyAsync(h => h.Id == chosen, cancellationToken))
            throw new AppValidationException("Отель для подтверждения не найден.");

        var previousHotelId = mapping.HotelId;
        mapping.HotelId = chosen;
        mapping.CandidateHotelId = chosen;
        mapping.State = MappingStates.Confirmed;
        mapping.ReviewedBy = reviewerId;
        mapping.ReviewedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);

        if (previousHotelId is { } orphan && orphan != chosen)
            await DeleteOrphanHotelAsync(orphan, cancellationToken);

        return (await ListAsync(null, "hotel", cancellationToken)).Single(m => m.Id == mapping.Id);
    }

    private async Task<MappingAdminDto> RejectHotelAsync(HotelMapping mapping, Guid reviewerId, CancellationToken cancellationToken)
    {
        if (mapping.State != MappingStates.Pending)
            throw new ConflictException("Сопоставление уже рассмотрено.");

        if (mapping.HotelId is null)
        {
            var source = ReadHotel(mapping.Raw) ?? throw new AppValidationException("Нет исходных данных отеля.");
            var countryId = await ResolveMappedIdAsync(mapping.SourceId, DictionaryMapKinds.Country, source.CountryCode, cancellationToken)
                ?? throw new AppValidationException("Страна отеля не сопоставлена.");
            var resortId = await ResolveMappedIdAsync(mapping.SourceId, DictionaryMapKinds.Resort, source.ResortCode, cancellationToken)
                ?? throw new AppValidationException("Курорт отеля не сопоставлен.");
            var created = new Hotel
            {
                Id = Guid.NewGuid(),
                Name = source.Name,
                NormalizedName = HotelNameNormalizer.Normalize(source.Name),
                CountryId = countryId,
                ResortId = resortId,
                Stars = source.Stars,
                Latitude = source.Latitude,
                Longitude = source.Longitude
            };
            db.Hotels.Add(created);
            mapping.HotelId = created.Id;
        }

        mapping.State = MappingStates.Rejected;
        mapping.ReviewedBy = reviewerId;
        mapping.ReviewedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return (await ListAsync(null, "hotel", cancellationToken)).Single(m => m.Id == mapping.Id);
    }

    private async Task<MappingAdminDto> ConfirmMealAsync(SourceDictionaryMap mapping, Guid? targetId, CancellationToken cancellationToken)
    {
        if (mapping.State != MappingStates.Pending)
            throw new ConflictException("Сопоставление уже рассмотрено.");
        if (targetId is not { } mealId || !await db.MealTypes.AnyAsync(m => m.Id == mealId, cancellationToken))
            throw new AppValidationException("Не указан тип питания для подтверждения.");

        mapping.TargetId = mealId;
        mapping.State = MappingStates.Confirmed;
        await db.SaveChangesAsync(cancellationToken);
        return (await ListAsync(null, "meal", cancellationToken)).Single(m => m.Id == mapping.Id);
    }

    private async Task DeleteOrphanHotelAsync(Guid hotelId, CancellationToken cancellationToken)
    {
        var used = await db.HotelMappings.AnyAsync(m => m.HotelId == hotelId, cancellationToken);
        if (used)
            return;
        var hotel = await db.Hotels.FirstOrDefaultAsync(h => h.Id == hotelId, cancellationToken);
        if (hotel is null)
            return;
        db.Hotels.Remove(hotel);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Guid?> ResolveMappedIdAsync(Guid sourceId, string kind, string code, CancellationToken cancellationToken)
    {
        var map = await db.SourceDictionaryMaps.AsNoTracking()
            .FirstOrDefaultAsync(m => m.SourceId == sourceId && m.Kind == kind && m.SourceCode == code, cancellationToken);
        return map?.TargetId;
    }

    private static string? ReadHotelName(string raw) => ReadHotel(raw)?.Name;

    private static SourceHotel? ReadHotel(string raw)
    {
        try
        {
            return JsonSerializer.Deserialize<SourceHotel>(raw, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
