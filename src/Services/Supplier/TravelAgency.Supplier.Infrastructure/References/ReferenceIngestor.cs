using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Dictionaries;
using TravelAgency.Supplier.Application.Matching;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Domain.Matching;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;

namespace TravelAgency.Supplier.Infrastructure.References;

public sealed class ReferenceIngestor(SupplierDbContext db, IOptions<HotelMatchOptions> options) : IReferenceIngestor
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> SourceGates = new();
    private const int DeadlockAttempts = 3;
    private const long CrossSourceLockKey = 451_000_447;

    public async Task ExecuteExclusiveAsync(Guid sourceId, Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        var gate = SourceGates.GetOrAdd(sourceId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        var opened = false;
        var locked = false;
        var crossLocked = false;
        try
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
            opened = true;
            await ExecuteAdvisoryAsync("SELECT pg_advisory_lock(@key)", CrossSourceLockKey, cancellationToken);
            crossLocked = true;
            var key = BitConverter.ToInt64(sourceId.ToByteArray(), 0);
            await ExecuteAdvisoryAsync("SELECT pg_advisory_lock(@key)", key, cancellationToken);
            locked = true;
            try
            {
                await work(cancellationToken);
            }
            finally
            {
                if (locked)
                {
                    try
                    {
                        await ExecuteAdvisoryAsync("SELECT pg_advisory_unlock(@key)", BitConverter.ToInt64(sourceId.ToByteArray(), 0), CancellationToken.None);
                    }
                    catch (Exception)
                    {
                        // Сбой unlock не должен скрыть ошибку загрузки и не должен пометить успешную загрузку как failed: закрытие соединения снимает сессионную блокировку.
                    }
                }

                if (crossLocked)
                {
                    try
                    {
                        await ExecuteAdvisoryAsync("SELECT pg_advisory_unlock(@key)", CrossSourceLockKey, CancellationToken.None);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }
        finally
        {
            try
            {
                if (opened)
                    await db.Database.CloseConnectionAsync();
            }
            catch (Exception)
            {
                // Закрытие соединения всё равно снимает блокировку на стороне сервера при обрыве.
            }

            gate.Release();
        }
    }

    private async Task ExecuteAdvisoryAsync(string sql, long key, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 0;
        command.CommandText = sql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "key";
        parameter.Value = key;
        command.Parameters.Add(parameter);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> IngestDictionariesAsync(
        Guid sourceId,
        Func<DictionaryKind, string?, CancellationToken, Task<DictionaryPage>> fetch,
        CancellationToken cancellationToken)
    {
        var upserted = 0;
        upserted += await IngestKindAsync(sourceId, DictionaryKind.Countries, fetch, cancellationToken);
        upserted += await IngestKindAsync(sourceId, DictionaryKind.Resorts, fetch, cancellationToken);
        upserted += await IngestKindAsync(sourceId, DictionaryKind.DepartureCities, fetch, cancellationToken);
        upserted += await IngestKindAsync(sourceId, DictionaryKind.Meals, fetch, cancellationToken);
        upserted += await IngestKindAsync(sourceId, DictionaryKind.Operators, fetch, cancellationToken);
        return upserted;
    }

    public async Task<int> IngestHotelsAsync(
        Guid sourceId,
        Func<string?, CancellationToken, Task<HotelPage>> fetch,
        CancellationToken cancellationToken)
    {
        var upserted = 0;
        string? cursor = null;
        do
        {
            var page = await fetch(cursor, cancellationToken);
            foreach (var hotel in page.Items)
                upserted += await IngestHotelAsync(sourceId, hotel, cancellationToken);
            cursor = page.NextCursor;
        } while (!string.IsNullOrEmpty(cursor));

        return upserted;
    }

    private async Task<int> IngestKindAsync(
        Guid sourceId,
        DictionaryKind kind,
        Func<DictionaryKind, string?, CancellationToken, Task<DictionaryPage>> fetch,
        CancellationToken cancellationToken)
    {
        var upserted = 0;
        string? cursor = null;
        do
        {
            var page = await fetch(kind, cursor, cancellationToken);
            foreach (var item in page.Items)
                upserted += await IngestDictionaryItemAsync(sourceId, kind, item, cancellationToken);
            cursor = page.NextCursor;
        } while (!string.IsNullOrEmpty(cursor));

        return upserted;
    }

    private async Task<int> IngestDictionaryItemAsync(
        Guid sourceId, DictionaryKind kind, DictionaryItem item, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= DeadlockAttempts; attempt++)
        {
            try
            {
                return await IngestDictionaryItemOnceAsync(sourceId, kind, item, cancellationToken);
            }
            catch (DbUpdateException ex) when (IsDeadlock(ex) && attempt < DeadlockAttempts)
            {
                db.ChangeTracker.Clear();
            }
        }

        throw new InvalidOperationException("Не удалось записать сопоставление справочника после повторных попыток.");
    }

    private async Task<int> IngestDictionaryItemOnceAsync(
        Guid sourceId, DictionaryKind kind, DictionaryItem item, CancellationToken cancellationToken)
    {
        var mapKind = kind switch
        {
            DictionaryKind.Countries => DictionaryMapKinds.Country,
            DictionaryKind.Resorts => DictionaryMapKinds.Resort,
            DictionaryKind.DepartureCities => DictionaryMapKinds.DepartureCity,
            DictionaryKind.Meals => DictionaryMapKinds.Meal,
            DictionaryKind.Operators => DictionaryMapKinds.Operator,
            _ => null
        };
        if (mapKind is null)
            return 0;

        var existing = await db.SourceDictionaryMaps
            .FirstOrDefaultAsync(m => m.SourceId == sourceId && m.Kind == mapKind && m.SourceCode == item.Code, cancellationToken);
        if (existing is not null)
        {
            existing.SourceName = item.Name;
            if (existing.State == MappingStates.Pending)
            {
                await db.SaveChangesAsync(cancellationToken);
                return 0;
            }

            await db.SaveChangesAsync(cancellationToken);
            return 0;
        }

        Guid? targetId;
        string state;
        switch (kind)
        {
            case DictionaryKind.Countries:
                targetId = await GetOrCreateCountryAsync(item.Name, cancellationToken);
                state = MappingStates.Auto;
                break;
            case DictionaryKind.Resorts:
                targetId = await GetOrCreateResortAsync(sourceId, item, cancellationToken);
                state = MappingStates.Auto;
                break;
            case DictionaryKind.DepartureCities:
                targetId = await GetOrCreateCityAsync(item.Name, cancellationToken);
                state = MappingStates.Auto;
                break;
            case DictionaryKind.Operators:
                targetId = await GetOrCreateOperatorAsync(item.Name, cancellationToken);
                state = MappingStates.Auto;
                break;
            case DictionaryKind.Meals:
                (targetId, state) = await MapMealAsync(item, cancellationToken);
                break;
            default:
                return 0;
        }

        db.SourceDictionaryMaps.Add(new SourceDictionaryMap
        {
            Id = Guid.NewGuid(),
            SourceId = sourceId,
            Kind = mapKind,
            SourceCode = item.Code,
            SourceName = item.Name,
            TargetId = targetId,
            State = state
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return 1;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            return 0;
        }
    }

    private async Task<(Guid TargetId, string State)> MapMealAsync(DictionaryItem item, CancellationToken cancellationToken)
    {
        var meals = await db.MealTypes.ToListAsync(cancellationToken);
        var other = meals.Single(m => m.Code == MealCodes.Other);
        var byCode = meals.FirstOrDefault(m =>
            m.Code != MealCodes.Other && string.Equals(m.Code, item.Code, StringComparison.OrdinalIgnoreCase));
        if (byCode is not null)
            return (byCode.Id, MappingStates.Auto);

        var byName = meals.FirstOrDefault(m =>
            m.Code != MealCodes.Other && string.Equals(m.Name, item.Name, StringComparison.OrdinalIgnoreCase));
        if (byName is not null)
            return (byName.Id, MappingStates.Auto);

        return (other.Id, MappingStates.Pending);
    }

    private Task<Guid> GetOrCreateCountryAsync(string name, CancellationToken cancellationToken)
        => GetOrCreateAsync(
            ct => db.Countries.Where(c => c.Name.ToLower() == name.ToLower()).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct),
            () =>
            {
                var created = new Country { Id = Guid.NewGuid(), Name = name };
                db.Countries.Add(created);
                return created.Id;
            },
            cancellationToken);

    private async Task<Guid> GetOrCreateResortAsync(Guid sourceId, DictionaryItem item, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(item.ParentCode))
            throw new SourceContractException("У курорта нет кода страны.");

        var countryMap = await db.SourceDictionaryMaps.FirstOrDefaultAsync(
            m => m.SourceId == sourceId && m.Kind == DictionaryMapKinds.Country && m.SourceCode == item.ParentCode,
            cancellationToken);
        if (countryMap?.TargetId is not { } countryId)
            throw new SourceContractException("Страна курорта ещё не сопоставлена.");

        return await GetOrCreateAsync(
            ct => db.Resorts.Where(r => r.CountryId == countryId && r.Name.ToLower() == item.Name.ToLower())
                .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct),
            () =>
            {
                var created = new Resort { Id = Guid.NewGuid(), CountryId = countryId, Name = item.Name };
                db.Resorts.Add(created);
                return created.Id;
            },
            cancellationToken);
    }

    private Task<Guid> GetOrCreateCityAsync(string name, CancellationToken cancellationToken)
        => GetOrCreateAsync(
            ct => db.DepartureCities.Where(c => c.Name.ToLower() == name.ToLower()).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct),
            () =>
            {
                var created = new DepartureCity { Id = Guid.NewGuid(), Name = name };
                db.DepartureCities.Add(created);
                return created.Id;
            },
            cancellationToken);

    private Task<Guid> GetOrCreateOperatorAsync(string name, CancellationToken cancellationToken)
        => GetOrCreateAsync(
            ct => db.Operators.Where(o => o.Name.ToLower() == name.ToLower()).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(ct),
            () =>
            {
                var created = new Operator { Id = Guid.NewGuid(), Name = name };
                db.Operators.Add(created);
                return created.Id;
            },
            cancellationToken);

    private async Task<int> IngestHotelAsync(Guid sourceId, SourceHotel source, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= DeadlockAttempts; attempt++)
        {
            try
            {
                return await IngestHotelOnceAsync(sourceId, source, cancellationToken);
            }
            catch (DbUpdateException ex) when (IsDeadlock(ex) && attempt < DeadlockAttempts)
            {
                db.ChangeTracker.Clear();
            }
        }

        throw new InvalidOperationException("Не удалось записать отель после повторных попыток.");
    }

    private async Task<int> IngestHotelOnceAsync(Guid sourceId, SourceHotel source, CancellationToken cancellationToken)
    {
        var existing = await db.HotelMappings
            .FirstOrDefaultAsync(m => m.SourceId == sourceId && m.SourceHotelCode == source.Code, cancellationToken);
        if (existing is not null)
        {
            if (existing.State == MappingStates.Pending)
                return 0;

            if (existing.HotelId is { } hotelId && existing.State is MappingStates.Auto or MappingStates.Confirmed or MappingStates.Rejected)
                await RefreshHotelAsync(hotelId, sourceId, source, cancellationToken);
            return 0;
        }

        var countryId = await ResolveMappedIdAsync(sourceId, DictionaryMapKinds.Country, source.CountryCode, cancellationToken);
        var resortId = await ResolveMappedIdAsync(sourceId, DictionaryMapKinds.Resort, source.ResortCode, cancellationToken);
        if (countryId is null || resortId is null)
            throw new SourceContractException("Отель ссылается на несопоставленную страну или курорт.");

        var pendingPlaceholders = await db.HotelMappings
            .Where(m => m.State == MappingStates.Pending && m.HotelId != null)
            .Select(m => m.HotelId!.Value)
            .ToListAsync(cancellationToken);
        var hotels = await db.Hotels
            .Where(h => h.CountryId == countryId && !pendingPlaceholders.Contains(h.Id))
            .ToListAsync(cancellationToken);
        var input = ToInput(source, countryId.Value, resortId.Value);
        var scored = hotels
            .Select(h => (h.Id, HotelMatchScorer.Score(input, ToInput(h))))
            .Where(x => x.Item2 > 0)
            .ToList();
        var decision = HotelMatchDecision.Decide(scored, options.Value.AutoThreshold, options.Value.PendingThreshold);
        var raw = JsonSerializer.Serialize(source, Json);

        if (decision.Kind == HotelMatchKind.Auto && decision.CandidateHotelId is { } matched)
        {
            db.HotelMappings.Add(NewMapping(sourceId, source.Code, matched, matched, decision.Score, MappingStates.Auto, raw));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return 1;
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                db.ChangeTracker.Clear();
                return 0;
            }
        }

        var created = CreateHotel(source, countryId.Value, resortId.Value);
        db.Hotels.Add(created);

        if (decision.Kind == HotelMatchKind.Pending)
        {
            db.HotelMappings.Add(NewMapping(
                sourceId, source.Code, created.Id, decision.CandidateHotelId, decision.Score, MappingStates.Pending, raw));
        }
        else
        {
            db.HotelMappings.Add(NewMapping(
                sourceId, source.Code, created.Id, null, decision.Score, MappingStates.Auto, raw));
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return 1;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            return 0;
        }
    }

    private async Task RefreshHotelAsync(Guid hotelId, Guid sourceId, SourceHotel source, CancellationToken cancellationToken)
    {
        var owners = await db.HotelMappings.CountAsync(m => m.HotelId == hotelId, cancellationToken);
        if (owners != 1)
            return;

        var hotel = await db.Hotels.FirstOrDefaultAsync(h => h.Id == hotelId, cancellationToken);
        if (hotel is null)
            return;

        var countryId = await ResolveMappedIdAsync(sourceId, DictionaryMapKinds.Country, source.CountryCode, cancellationToken);
        var resortId = await ResolveMappedIdAsync(sourceId, DictionaryMapKinds.Resort, source.ResortCode, cancellationToken);
        hotel.Name = source.Name;
        hotel.NormalizedName = HotelNameNormalizer.Normalize(source.Name);
        if (countryId is { } c)
            hotel.CountryId = c;
        if (resortId is { } r)
            hotel.ResortId = r;
        if (source.Stars is not null)
            hotel.Stars = source.Stars;
        if (source.Latitude is not null)
            hotel.Latitude = source.Latitude;
        if (source.Longitude is not null)
            hotel.Longitude = source.Longitude;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Guid> GetOrCreateAsync(
        Func<CancellationToken, Task<Guid?>> find,
        Func<Guid> create,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= DeadlockAttempts; attempt++)
        {
            if (await find(cancellationToken) is { } existing)
                return existing;

            var createdId = create();
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return createdId;
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                db.ChangeTracker.Clear();
                if (await find(cancellationToken) is { } raced)
                    return raced;
            }
            catch (DbUpdateException ex) when (IsDeadlock(ex) && attempt < DeadlockAttempts)
            {
                db.ChangeTracker.Clear();
            }
        }

        throw new InvalidOperationException("Не удалось записать справочник после повторных попыток.");
    }

    private static bool IsUniqueViolation(Exception error)
        => HasSqlState(error, PostgresErrorCodes.UniqueViolation);

    private static bool IsDeadlock(Exception error)
        => HasSqlState(error, PostgresErrorCodes.DeadlockDetected);

    private static bool HasSqlState(Exception error, string sqlState)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres && postgres.SqlState == sqlState)
                return true;
        }

        return false;
    }

    private async Task<Guid?> ResolveMappedIdAsync(Guid sourceId, string kind, string code, CancellationToken cancellationToken)
    {
        var map = await db.SourceDictionaryMaps.AsNoTracking()
            .FirstOrDefaultAsync(m => m.SourceId == sourceId && m.Kind == kind && m.SourceCode == code, cancellationToken);
        return map?.TargetId;
    }

    private static Hotel CreateHotel(SourceHotel source, Guid countryId, Guid resortId) => new()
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

    private static HotelMapping NewMapping(
        Guid sourceId, string code, Guid? hotelId, Guid? candidateId, double score, string state, string raw) => new()
    {
        Id = Guid.NewGuid(),
        SourceId = sourceId,
        SourceHotelCode = code,
        HotelId = hotelId,
        CandidateHotelId = candidateId,
        Score = score,
        State = state,
        Raw = raw
    };

    private static HotelMatchInput ToInput(SourceHotel source, Guid countryId, Guid resortId)
        => new(source.Name, HotelNameNormalizer.Normalize(source.Name), countryId, resortId, source.Stars, source.Latitude, source.Longitude);

    private static HotelMatchInput ToInput(Hotel hotel)
        => new(hotel.Name, hotel.NormalizedName, hotel.CountryId, hotel.ResortId, hotel.Stars, hotel.Latitude, hotel.Longitude);
}
