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
            upserted += await IngestHotelPageAsync(sourceId, page.Items, cancellationToken);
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

    private async Task<int> IngestHotelPageAsync(
        Guid sourceId, IReadOnlyList<SourceHotel> items, CancellationToken cancellationToken)
    {
        if (items.Count == 0)
            return 0;

        for (var attempt = 1; attempt <= DeadlockAttempts; attempt++)
        {
            try
            {
                return await IngestHotelPageOnceAsync(sourceId, items, cancellationToken);
            }
            catch (DbUpdateException ex) when ((IsDeadlock(ex) || IsUniqueViolation(ex)) && attempt < DeadlockAttempts)
            {
                db.ChangeTracker.Clear();
            }
        }

        throw new InvalidOperationException("Не удалось записать страницу отелей после повторных попыток.");
    }

    private async Task<int> IngestHotelPageOnceAsync(
        Guid sourceId, IReadOnlyList<SourceHotel> items, CancellationToken cancellationToken)
    {
        var codes = items.Select(h => h.Code).Distinct(StringComparer.Ordinal).ToList();
        var existingMaps = await db.HotelMappings
            .Where(m => m.SourceId == sourceId && codes.Contains(m.SourceHotelCode))
            .ToListAsync(cancellationToken);
        var existingByCode = existingMaps.ToDictionary(m => m.SourceHotelCode, StringComparer.Ordinal);

        var countryCodes = items.Select(h => h.CountryCode).Distinct(StringComparer.Ordinal).ToList();
        var resortCodes = items.Select(h => h.ResortCode).Distinct(StringComparer.Ordinal).ToList();
        var dictionaryMaps = await db.SourceDictionaryMaps.AsNoTracking()
            .Where(m => m.SourceId == sourceId
                        && ((m.Kind == DictionaryMapKinds.Country && countryCodes.Contains(m.SourceCode))
                            || (m.Kind == DictionaryMapKinds.Resort && resortCodes.Contains(m.SourceCode))))
            .ToListAsync(cancellationToken);
        var countryByCode = dictionaryMaps
            .Where(m => m.Kind == DictionaryMapKinds.Country && m.TargetId is not null)
            .ToDictionary(m => m.SourceCode, m => m.TargetId!.Value, StringComparer.Ordinal);
        var resortByCode = dictionaryMaps
            .Where(m => m.Kind == DictionaryMapKinds.Resort && m.TargetId is not null)
            .ToDictionary(m => m.SourceCode, m => m.TargetId!.Value, StringComparer.Ordinal);

        var pendingPlaceholders = (await db.HotelMappings
                .Where(m => m.State == MappingStates.Pending && m.HotelId != null)
                .Select(m => m.HotelId!.Value)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var newHotels = new List<(SourceHotel Source, Guid CountryId, Guid ResortId)>();
        foreach (var source in items)
        {
            if (existingByCode.ContainsKey(source.Code))
                continue;
            if (!countryByCode.TryGetValue(source.CountryCode, out var countryId)
                || !resortByCode.TryGetValue(source.ResortCode, out var resortId))
                throw new SourceContractException("Отель ссылается на несопоставленную страну или курорт.");
            newHotels.Add((source, countryId, resortId));
        }

        var candidates = await LoadMatchCandidatesAsync(newHotels, pendingPlaceholders, cancellationToken);
        var candidatesById = candidates.ToDictionary(h => h.Id);

        var refreshHotelIds = existingMaps
            .Where(m => m.HotelId is not null
                        && m.State is MappingStates.Auto or MappingStates.Confirmed or MappingStates.Rejected)
            .Select(m => m.HotelId!.Value)
            .Distinct()
            .ToList();
        var ownerCounts = refreshHotelIds.Count == 0
            ? new Dictionary<Guid, int>()
            : await db.HotelMappings
                .Where(m => m.HotelId != null && refreshHotelIds.Contains(m.HotelId.Value))
                .GroupBy(m => m.HotelId!.Value)
                .Select(g => new { HotelId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.HotelId, x => x.Count, cancellationToken);
        if (refreshHotelIds.Count > 0)
        {
            var refreshHotels = await db.Hotels
                .Where(h => refreshHotelIds.Contains(h.Id))
                .ToListAsync(cancellationToken);
            foreach (var hotel in refreshHotels)
                candidatesById[hotel.Id] = hotel;
        }

        var upserted = 0;
        foreach (var source in items)
        {
            if (existingByCode.TryGetValue(source.Code, out var existing))
            {
                ApplyExistingMapping(existing, source, countryByCode, resortByCode, ownerCounts, candidatesById);
                continue;
            }

            var countryId = countryByCode[source.CountryCode];
            var resortId = resortByCode[source.ResortCode];
            var input = ToInput(source, countryId, resortId);
            var scored = candidatesById.Values
                .Where(h => h.CountryId == countryId && !pendingPlaceholders.Contains(h.Id))
                .Select(h => (h.Id, HotelMatchScorer.Score(input, ToInput(h))))
                .Where(x => x.Item2 > 0)
                .ToList();
            var decision = HotelMatchDecision.Decide(scored, options.Value.AutoThreshold, options.Value.PendingThreshold);
            var raw = JsonSerializer.Serialize(source, Json);

            HotelMapping mapping;
            if (decision.Kind == HotelMatchKind.Auto && decision.CandidateHotelId is { } matched)
            {
                mapping = NewMapping(sourceId, source.Code, matched, matched, decision.Score, MappingStates.Auto, raw);
                ownerCounts[matched] = ownerCounts.GetValueOrDefault(matched) + 1;
            }
            else
            {
                var created = CreateHotel(source, countryId, resortId);
                db.Hotels.Add(created);
                candidatesById[created.Id] = created;
                ownerCounts[created.Id] = 1;
                if (decision.Kind == HotelMatchKind.Pending)
                {
                    pendingPlaceholders.Add(created.Id);
                    mapping = NewMapping(
                        sourceId, source.Code, created.Id, decision.CandidateHotelId, decision.Score, MappingStates.Pending, raw);
                }
                else
                {
                    mapping = NewMapping(
                        sourceId, source.Code, created.Id, null, decision.Score, MappingStates.Auto, raw);
                }
            }

            db.HotelMappings.Add(mapping);
            existingByCode[source.Code] = mapping;
            upserted++;
        }

        await db.SaveChangesAsync(cancellationToken);
        return upserted;
    }

    private async Task<List<Hotel>> LoadMatchCandidatesAsync(
        List<(SourceHotel Source, Guid CountryId, Guid ResortId)> newHotels,
        HashSet<Guid> pendingPlaceholders,
        CancellationToken cancellationToken)
    {
        if (newHotels.Count == 0)
            return [];

        var countryIds = newHotels.Select(h => h.CountryId).Distinct().ToList();
        var resortIds = newHotels.Select(h => h.ResortId).Distinct().ToList();
        var names = newHotels
            .Select(h => HotelNameNormalizer.Normalize(h.Source.Name))
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var coordinates = newHotels
            .Where(h => h.Source.Latitude is not null && h.Source.Longitude is not null)
            .Select(h => (Lat: h.Source.Latitude!.Value, Lon: h.Source.Longitude!.Value))
            .Distinct()
            .ToList();

        var found = new Dictionary<Guid, Hotel>();
        var countryHotels = db.Hotels.Where(h => countryIds.Contains(h.CountryId));
        if (pendingPlaceholders.Count > 0)
            countryHotels = countryHotels.Where(h => !pendingPlaceholders.Contains(h.Id));

        foreach (var hotel in await countryHotels.Where(h => resortIds.Contains(h.ResortId)).ToListAsync(cancellationToken))
            found[hotel.Id] = hotel;

        foreach (var (lat, lon) in coordinates)
        {
            var box = CoordinateBox(lat, lon);
            var nearby = await countryHotels
                .Where(h => h.Latitude != null && h.Longitude != null
                            && h.Latitude >= box.LatMin && h.Latitude <= box.LatMax
                            && h.Longitude >= box.LonMin && h.Longitude <= box.LonMax)
                .ToListAsync(cancellationToken);
            foreach (var hotel in nearby)
                found[hotel.Id] = hotel;
        }

        foreach (var name in names)
        {
            var similar = await countryHotels
                .Where(h => EF.Functions.TrigramsAreSimilar(h.NormalizedName, name))
                .ToListAsync(cancellationToken);
            foreach (var hotel in similar)
                found[hotel.Id] = hotel;
        }

        return found.Values.ToList();
    }

    private static void ApplyExistingMapping(
        HotelMapping existing,
        SourceHotel source,
        IReadOnlyDictionary<string, Guid> countryByCode,
        IReadOnlyDictionary<string, Guid> resortByCode,
        IDictionary<Guid, int> ownerCounts,
        IReadOnlyDictionary<Guid, Hotel> hotelsById)
    {
        if (existing.State == MappingStates.Pending)
            return;
        if (existing.HotelId is not { } hotelId
            || existing.State is not (MappingStates.Auto or MappingStates.Confirmed or MappingStates.Rejected))
            return;
        if (!ownerCounts.TryGetValue(hotelId, out var owners) || owners != 1)
            return;
        if (!hotelsById.TryGetValue(hotelId, out var hotel))
            return;

        hotel.Name = source.Name;
        hotel.NormalizedName = HotelNameNormalizer.Normalize(source.Name);
        if (countryByCode.TryGetValue(source.CountryCode, out var countryId))
            hotel.CountryId = countryId;
        if (resortByCode.TryGetValue(source.ResortCode, out var resortId))
            hotel.ResortId = resortId;
        if (source.Stars is not null)
            hotel.Stars = source.Stars;
        if (source.Latitude is not null)
            hotel.Latitude = source.Latitude;
        if (source.Longitude is not null)
            hotel.Longitude = source.Longitude;
    }

    private static (double LatMin, double LatMax, double LonMin, double LonMax) CoordinateBox(double lat, double lon)
    {
        const double padMeters = HotelMatchScorer.CoordinateMeters + 50;
        var latDelta = padMeters / 111_320d;
        var lonScale = Math.Max(0.01, Math.Cos(lat * Math.PI / 180d));
        var lonDelta = padMeters / (111_320d * lonScale);
        return (lat - latDelta, lat + latDelta, lon - lonDelta, lon + lonDelta);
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
