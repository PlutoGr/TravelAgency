using System.Globalization;
using TravelAgency.TourvisorFake.API.Catalog;
using TravelAgency.TourvisorFake.API.Options;
using TravelAgency.TourvisorFake.API.Search;
using TravelAgency.TourvisorFake.API.Storage;

namespace TravelAgency.TourvisorFake.API.Http;

internal static class ApiEndpoints
{
    public static void MapTourvisorApi(this WebApplication app)
    {
        var api = app.MapGroup("/search/api/v1");

        api.MapGet("/departures", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
            {
                if (!TryOptionalInt(http, "departureCountryId", out var countryId, out var error))
                    return error!;
                if (countryId is not null && countryId is not (1 or 2 or 3 or 4 or 5 or 99))
                    return Results.Json(new { error = "Некорректный departureCountryId" }, statusCode: 400);
                var items = catalog.Departures
                    .Where(d => countryId is null || d.DepartureCountryId == countryId)
                    .Select(d => new { id = d.Id, name = d.Name, nameGenitive = d.NameGenitive });
                return Results.Json(items);
            }));

        api.MapGet("/countries", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
            {
                if (!TryOptionalInt(http, "departureId", out var departureId, out var error))
                    return error!;
                if (departureId is not null && !catalog.DeparturesById.ContainsKey(departureId.Value))
                    return Results.Json(new { error = "Город вылета не найден" }, statusCode: 404);
                return Results.Json(catalog.Countries.Select(c => new { id = c.Id, name = c.Name }));
            }));

        api.MapGet("/regions", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
            {
                if (!TryOptionalInt(http, "countryId", out var countryId, out var error))
                    return error!;
                var items = catalog.Regions
                    .Where(r => countryId is null || r.CountryId == countryId)
                    .Select(r => new { id = r.Id, countryId = r.CountryId, name = r.Name });
                return Results.Json(items);
            }));

        api.MapGet("/operators", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
                Results.Json(catalog.Operators.Select(o => new { id = o.Id, name = o.Name, fullName = o.FullName, russianName = o.RussianName }))));

        api.MapGet("/meals", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
                Results.Json(catalog.Meals.Select(MealDto))));

        api.MapGet("/arrivals", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
            {
                if (!TryRequiredInt(http, "departureId", out var departureId, out var error))
                    return error!;
                if (!TryRequiredBool(http, "onlyCharter", out _, out error))
                    return error!;
                if (!catalog.DeparturesById.ContainsKey(departureId))
                    return Results.Json(new { error = "Город вылета не найден" }, statusCode: 404);
                return Results.Json(catalog.Arrivals.Select(a => new { id = a.Id, countryId = a.CountryId, name = a.Name, airportCode = a.AirportCode }));
            }));

        api.MapGet("/subregions", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
            {
                if (!TryOptionalInt(http, "countryId", out var countryId, out var error))
                    return error!;
                if (!TryOptionalInt(http, "regionId", out var regionId, out error))
                    return error!;
                var items = catalog.SubRegions.Where(s =>
                {
                    if (regionId is not null && s.RegionId != regionId)
                        return false;
                    if (countryId is null)
                        return true;
                    return catalog.RegionsById.TryGetValue(s.RegionId, out var region) && region.CountryId == countryId;
                }).Select(s => new { id = s.Id, regionId = s.RegionId, name = s.Name });
                return Results.Json(items);
            }));

        api.MapGet("/currencies", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
                Results.Json(catalog.Currencies.Select(c => new { id = c.Id, name = c.Name }))));

        api.MapGet("/currencies/{currencyId}/rates", (string currencyId, HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
            {
                if (!catalog.Currencies.Any(c => string.Equals(c.Id, currencyId, StringComparison.OrdinalIgnoreCase)))
                    return Results.Json(new { error = "Валюта не найдена" }, statusCode: 404);
                var shift = currencyId.ToUpperInvariant() switch
                {
                    "USD" => 0.0,
                    "EUR" => 1.5,
                    "CU" => 2.5,
                    _ => 0.5
                };
                return Results.Json(catalog.Operators.Select(o => new Dictionary<string, object?>
                {
                    ["operator"] = new { id = o.Id, name = o.Name, fullName = o.FullName, russianName = o.RussianName },
                    ["usd"] = 90.0 + o.Id % 5 + shift,
                    ["eur"] = 98.0 + o.Id % 5 + shift
                }));
            }));

        api.MapGet("/hotel-types", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
            {
                if (!TryRequiredInt(http, "countryId", out var countryId, out var error))
                    return error!;
                if (!catalog.CountriesById.ContainsKey(countryId))
                    return Results.Json(new { error = "Страна не найдена" }, statusCode: 404);
                return Results.Json(catalog.HotelTypes.Select(t => new { id = t.Id, name = t.Name }));
            }));

        api.MapGet("/hotel-group-services", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
                Results.Json(new[]
                {
                    new
                    {
                        id = 1,
                        name = "Основное",
                        items = new[] { new { id = 1, name = "Бассейн" }, new { id = 2, name = "Пляж" } }
                    }
                })));

        api.MapGet("/tours/dates", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options, TimeProvider clock) =>
            Guard(http, limits.Search, options.SearchRateLimitPerMinute, options.Token, () =>
            {
                if (!TryRequiredInt(http, "departureId", out var departureId, out var error))
                    return error!;
                if (!TryRequiredInt(http, "countryId", out var countryId, out error))
                    return error!;
                if (!catalog.DeparturesById.ContainsKey(departureId))
                    return Results.Json(new { error = "Город вылета не найден" }, statusCode: 404);
                if (!catalog.CountriesById.ContainsKey(countryId))
                    return Results.Json(new { error = "Страна не найдена" }, statusCode: 404);
                var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                var dates = Enumerable.Range(1, 30).Select(i => today.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                return Results.Json(dates);
            }));

        api.MapGet("/hotels", (HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () => ListHotels(http, catalog)));

        api.MapGet("/hotels/{hotelId:int}", (int hotelId, HttpContext http, CatalogSnapshot catalog, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Dictionaries, options.DictionaryRateLimitPerMinute, options.Token, () =>
            {
                if (!catalog.HotelsById.TryGetValue(hotelId, out var hotel))
                    return Results.Json(new { error = "Отель не найден" }, statusCode: 404);
                return Results.Json(HotelDetails(http, catalog, hotel));
            }));

        api.MapGet("/tours/search", (HttpContext http, CatalogSnapshot catalog, SearchStore searches, RateLimitState limits, TourvisorFakeOptions options, TimeProvider clock) =>
            Guard(http, limits.Search, options.SearchRateLimitPerMinute, options.Token, () => StartSearch(http, catalog, searches, clock)));

        api.MapGet("/tours/search/{searchId:int}/status", (int searchId, HttpContext http, CatalogSnapshot catalog, SearchStore searches, OfferGenerator offers, RateLimitState limits, TourvisorFakeOptions options, TimeProvider clock) =>
            Guard(http, limits.Search, options.SearchRateLimitPerMinute, options.Token, () => SearchStatus(http, searchId, catalog, searches, offers, clock)));

        api.MapGet("/tours/search/{searchId:int}", (int searchId, HttpContext http, CatalogSnapshot catalog, SearchStore searches, OfferGenerator offers, RateLimitState limits, TourvisorFakeOptions options, TimeProvider clock) =>
            Guard(http, limits.Search, options.SearchRateLimitPerMinute, options.Token, () => SearchResults(http, searchId, catalog, searches, offers, clock)));

        api.MapGet("/tours/{tourId:int}", (int tourId, HttpContext http, CatalogSnapshot catalog, OfferGenerator offers, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Search, options.SearchRateLimitPerMinute, options.Token, () => TourDetails(http, tourId, catalog, offers)));

        api.MapGet("/tours/{tourId:int}/flights", (int tourId, HttpContext http, CatalogSnapshot catalog, OfferGenerator offers, RateLimitState limits, TourvisorFakeOptions options) =>
            Guard(http, limits.Search, options.SearchRateLimitPerMinute, options.Token, () => TourFlights(http, tourId, catalog, offers)));

        api.MapGet("/tours/hots", (HttpContext http, TourvisorFakeOptions options) =>
            AuthOr(http, options.Token, () => Results.Json(new { error = "Метод не реализован" }, statusCode: 404)));
        api.MapGet("/rooms", (HttpContext http, TourvisorFakeOptions options) =>
            AuthOr(http, options.Token, () => Results.Json(new { error = "Метод не реализован" }, statusCode: 404)));

        app.MapGet("/photos", () => Results.NotFound());
        app.MapGet("/photos/{**path}", async (string? path, HttpContext http, IPhotoStorage storage, PhotoIndex photos) =>
        {
            var fileName = path ?? string.Empty;
            if (!IsSafePhotoName(fileName) || !photos.ByFileName.ContainsKey(fileName))
                return Results.NotFound();
            var stream = await storage.OpenAsync(fileName, http.RequestAborted);
            if (stream is null)
                return Results.NotFound();
            return Results.File(stream, "image/jpeg");
        });
    }

    private static IResult ListHotels(HttpContext http, CatalogSnapshot catalog)
    {
        if (!TryRequiredInt(http, "countryId", out var countryId, out var error))
            return error!;
        if (!catalog.CountriesById.ContainsKey(countryId))
            return Results.Json(new { error = "Страна не найдена" }, statusCode: 404);
        if (!TryOptionalInt(http, "regionId", out var regionId, out error))
            return error!;
        if (!TryOptionalInt(http, "category", out var category, out error))
            return error!;
        if (!TryOptionalDouble(http, "rating", out var rating, out error))
            return error!;
        var types = ParseIntList(http, "types");
        var page = 1;
        var limit = 20;
        if (http.Request.Query.ContainsKey("page") && (!TryRequiredInt(http, "page", out page, out error) || page < 1))
            return Results.Json(new { error = "Некорректная страница" }, statusCode: 400);
        if (http.Request.Query.ContainsKey("limit") && !TryRequiredInt(http, "limit", out limit, out error))
            return error!;
        if (limit < 1 || limit > 1000)
            return Results.Json(new { error = "Некорректный limit" }, statusCode: 400);

        var filtered = catalog.Hotels
            .Where(h => h.CountryId == countryId)
            .Where(h => regionId is null || h.RegionId == regionId)
            .Where(h => category is null || h.Category >= category)
            .Where(h => rating is null || h.Rating >= rating)
            .Where(h => types.Count == 0 || types.Contains(h.Type))
            .OrderBy(h => h.Id)
            .ToArray();

        var total = filtered.Length;
        var pages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)limit);
        var items = filtered.Skip((page - 1) * limit).Take(limit).Select(h => HotelCompact(catalog, h)).ToArray();
        http.Response.Headers["X-Total-Count"] = total.ToString(CultureInfo.InvariantCulture);
        http.Response.Headers["X-Total-Pages"] = pages.ToString(CultureInfo.InvariantCulture);
        return Results.Json(items);
    }

    private static IResult StartSearch(HttpContext http, CatalogSnapshot catalog, SearchStore searches, TimeProvider clock)
    {
        if (!TryParseSearch(http, catalog, clock, out var query, out var error))
            return error!;
        if (!searches.TryStart(query!, out var searchId))
            return Results.Json(new { error = "Слишком много активных поисков" }, statusCode: 503);
        return Results.Json(new { searchId });
    }

    private static IResult SearchStatus(HttpContext http, int searchId, CatalogSnapshot catalog, SearchStore searches, OfferGenerator offers, TimeProvider clock)
    {
        var lookup = searches.TryGet(searchId, out var session);
        if (lookup == SearchLookup.Missing)
            return Results.Json("Поисковый запрос не найден", statusCode: 404);
        if (lookup == SearchLookup.Expired)
            return Results.Json("Ответ более недоступен", statusCode: 410);

        var progress = searches.Progress(session!);
        var groups = VisibleGroups(session!, searches, offers, clock);
        var minPrice = groups.SelectMany(g => g).Select(t => t.Key.Price).DefaultIfEmpty(0).Min();
        var operatorStatus = false;
        if (http.Request.Query.ContainsKey("operatorStatus")
            && !TryRequiredBool(http, "operatorStatus", out operatorStatus, out var error))
            return error!;

        if (!operatorStatus)
        {
            return Results.Json(new
            {
                searchId,
                status = progress >= 100 ? "complete" : "processing",
                progress,
                minPrice,
                timePassed = searches.TimePassedSeconds(session!)
            });
        }

        var byOperator = groups.SelectMany(g => g).GroupBy(t => t.Key.OperatorId)
            .Select(g =>
            {
                var op = catalog.OperatorsById[g.Key];
                return new
                {
                    operator_ = op,
                    status = progress >= 100 ? "complete" : "processing",
                    minPrice = g.Min(t => t.Key.Price)
                };
            })
            .Select(x => new Dictionary<string, object?>
            {
                ["operator"] = new { id = x.operator_.Id, name = x.operator_.Name, fullName = x.operator_.FullName, russianName = x.operator_.RussianName },
                ["status"] = x.status,
                ["minPrice"] = x.minPrice
            });

        return Results.Json(new Dictionary<string, object?>
        {
            ["searchId"] = searchId,
            ["status"] = progress >= 100 ? "complete" : "processing",
            ["progress"] = progress,
            ["minPrice"] = minPrice,
            ["timePassed"] = searches.TimePassedSeconds(session!),
            ["operatorStatus"] = byOperator
        });
    }

    private static IResult SearchResults(HttpContext http, int searchId, CatalogSnapshot catalog, SearchStore searches, OfferGenerator offers, TimeProvider clock)
    {
        if (!http.Request.Query.ContainsKey("limit"))
            return Results.Json(new { error = "Параметр limit обязателен" }, statusCode: 400);
        if (!TryRequiredInt(http, "limit", out var limit, out var error))
            return error!;
        if (limit < 1 || limit > 10000)
            return Results.Json(new { error = "Некорректный limit" }, statusCode: 400);

        var lookup = searches.TryGet(searchId, out var session);
        if (lookup == SearchLookup.Missing)
            return Results.Json("Поисковый запрос не найден", statusCode: 404);
        if (lookup == SearchLookup.Expired)
            return Results.Json("Ответ более недоступен", statusCode: 410);

        var groups = VisibleGroups(session!, searches, offers, clock).Take(limit);
        var payload = groups.Select(g => SearchHotel(http, catalog, g)).ToArray();
        return Results.Json(payload);
    }

    private static IResult TourDetails(HttpContext http, int tourId, CatalogSnapshot catalog, OfferGenerator offers)
    {
        if (!TryRequiredString(http, "currency", out var currency, out var error))
            return error!;
        var tour = offers.FindTour(tourId);
        if (tour is null)
            return Results.Json(new { error = "Тур не найден" }, statusCode: 404);
        var hotel = catalog.HotelsById[tour.Key.HotelId];
        var country = catalog.CountriesById[hotel.CountryId];
        var region = catalog.RegionsById[hotel.RegionId];
        var meal = catalog.MealsById[tour.Key.MealId];
        var op = catalog.OperatorsById[tour.Key.OperatorId];
        var departure = catalog.DeparturesById[tour.Key.DepartureId];
        return Results.Json(new
        {
            id = tour.Key.TourId.ToString(CultureInfo.InvariantCulture),
            name = hotel.Name,
            price = tour.Key.Price,
            currency,
            date = tour.Key.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            nights = tour.Key.Nights,
            adults = tour.Key.Adults,
            childs = tour.Key.Childs,
            meal = MealDto(meal),
            operator_ = (object?)null,
            roomId = tour.Key.RoomIndex + 1,
            roomType = tour.RoomType,
            placement = "2ADL",
            picture = PhotoUrl(http, hotel.PhotoFiles[0]),
            hotelDescription = CatalogBuilder.BuildDescription(catalog, hotel),
            departure = new { id = departure.Id, name = departure.Name, nameGenitive = departure.NameGenitive },
            hotel = HotelCompact(catalog, hotel),
            isCharter = tour.Key.IsCharter,
            isPromo = false,
            flightNights = 0,
            flightPlace = 2,
            hotelPlace = 2,
            fuelCharge = 0,
            operatorLink = ""
        }.WithOperator(op));
    }

    private static IResult TourFlights(HttpContext http, int tourId, CatalogSnapshot catalog, OfferGenerator offers)
    {
        if (!TryRequiredString(http, "currency", out var currency, out var error))
            return error!;
        var tour = offers.FindTour(tourId);
        if (tour is null)
            return Results.Json(new { error = "Тур не найден" }, statusCode: 404);

        var kind = Catalog.StableHash.Mod(596, tour.Key.TourId + ":" + tour.Key.HotelId + ":" + tour.Key.Date.DayNumber, 10);
        var unavailable = kind == 0;
        var changed = kind == 1;
        var price = changed ? tour.Key.Price + 1500 : tour.Key.Price;
        var departure = catalog.DeparturesById[tour.Key.DepartureId];
        var hotel = catalog.HotelsById[tour.Key.HotelId];
        var region = catalog.RegionsById[hotel.RegionId];
        var backDate = tour.Key.Date.AddDays(tour.Key.Nights);

        object Direction(string from, string to, DateOnly date, bool noPlaces) => new
        {
            number = "FV" + (1000 + tour.Key.TourId % 8000),
            plane = "Boeing 737",
            @class = "econom",
            baggage = 20,
            carryOn = "5 кг",
            noPlaces,
            onDemand = false,
            company = new { id = "FV", name = "Северный ветер", logo = "", thumb = "" },
            departure = new { date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), time = "08:00", port = new { id = from, name = from, shortName = from, timeZone = "Europe/Moscow" } },
            arrival = new { date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), time = "12:00", port = new { id = to, name = to, shortName = to, timeZone = "UTC" } },
            fuelCharges = new[] { new { name = "Топливный сбор", amount = 0, currency } }
        };

        return Results.Json(new
        {
            error = unavailable ? new { code = 1, reason = "Нет мест" } : null,
            flights = unavailable
                ? Array.Empty<object>()
                : new object[]
                {
                    new
                    {
                        isDefault = true,
                        dateForward = tour.Key.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        dateBackward = backDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        price = new { currency, value = price },
                        fuelCharge = new { currency, value = 0 },
                        forward = new[] { Direction(departure.Name, region.Name, tour.Key.Date, false) },
                        backward = new[] { Direction(region.Name, departure.Name, backDate, false) }
                    }
                },
            info = new
            {
                flags = new { noFlight = unavailable, noInsurance = false, noMeal = false, noTransfer = false },
                surcharges = new[] { new { name = "Топливный сбор", amount = 0, currency } }
            }
        });
    }

    private static IReadOnlyList<IGrouping<int, GeneratedTour>> VisibleGroups(
        SearchSession session,
        SearchStore searches,
        OfferGenerator offers,
        TimeProvider clock)
    {
        var progress = searches.Progress(session);
        if (progress <= 0)
            return [];
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var all = offers.Generate(session.Query, today);
        if (progress >= 100)
            return all;
        var take = Math.Max(1, (int)Math.Ceiling(all.Count * (progress / 100.0)));
        return all.Take(take).ToArray();
    }

    private static object SearchHotel(HttpContext http, CatalogSnapshot catalog, IGrouping<int, GeneratedTour> group)
    {
        var hotel = catalog.HotelsById[group.Key];
        var country = catalog.CountriesById[hotel.CountryId];
        var region = catalog.RegionsById[hotel.RegionId];
        var tours = group.Select(t =>
        {
            var meal = catalog.MealsById[t.Key.MealId];
            var op = catalog.OperatorsById[t.Key.OperatorId];
            return new Dictionary<string, object?>
            {
                ["id"] = t.Key.TourId.ToString(CultureInfo.InvariantCulture),
                ["name"] = hotel.Name,
                ["price"] = t.Key.Price,
                ["currency"] = t.Key.Currency,
                ["date"] = t.Key.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["nights"] = t.Key.Nights,
                ["adults"] = t.Key.Adults,
                ["childs"] = t.Key.Childs,
                ["meal"] = MealDto(meal),
                ["operator"] = new { id = op.Id, name = op.Name, fullName = op.FullName, russianName = op.RussianName },
                ["roomId"] = t.Key.RoomIndex + 1,
                ["roomType"] = t.RoomType,
                ["placement"] = "2ADL",
                ["isCharter"] = t.Key.IsCharter,
                ["isPromo"] = false,
                ["flightNights"] = 0,
                ["flightPlace"] = 2,
                ["hotelPlace"] = 2,
                ["fuelCharge"] = 0
            };
        }).ToArray();

        return new
        {
            id = hotel.Id,
            name = hotel.Name,
            country = new { id = country.Id, name = country.Name },
            region = new { id = region.Id, countryId = region.CountryId, name = region.Name },
            price = group.Min(t => t.Key.Price),
            currency = group.First().Key.Currency,
            category = hotel.Category,
            rating = hotel.Rating,
            latitude = hotel.Latitude,
            longitude = hotel.Longitude,
            picturelink = PhotoUrl(http, hotel.PhotoFiles[0]),
            hasDescription = true,
            hasPictures = true,
            hotelDescription = CatalogBuilder.BuildDescription(catalog, hotel),
            hotelDescriptionLink = "",
            seaDistance = hotel.HolidayType == "пляжи" ? 200 : 0,
            tours
        };
    }

    private static object HotelCompact(CatalogSnapshot catalog, HotelRecord hotel)
    {
        var country = catalog.CountriesById[hotel.CountryId];
        var region = catalog.RegionsById[hotel.RegionId];
        return new
        {
            id = hotel.Id,
            name = hotel.Name,
            category = hotel.Category,
            rating = hotel.Rating,
            type = hotel.Type,
            country = new { id = country.Id, name = country.Name },
            region = new { id = region.Id, countryId = region.CountryId, name = region.Name },
            common = new { latitude = hotel.Latitude, longitude = hotel.Longitude }
        };
    }

    private static object HotelDetails(HttpContext http, CatalogSnapshot catalog, HotelRecord hotel)
    {
        var country = catalog.CountriesById[hotel.CountryId];
        var region = catalog.RegionsById[hotel.RegionId];
        return new
        {
            id = hotel.Id,
            name = hotel.Name,
            category = hotel.Category,
            rating = hotel.Rating,
            type = hotel.Type,
            country = new { id = country.Id, name = country.Name },
            region = new { id = region.Id, countryId = region.CountryId, name = region.Name },
            roomTypes = string.Join(", ", hotel.RoomTypes),
            images = hotel.PhotoFiles.Select(f => PhotoUrl(http, f)).ToArray(),
            common = new
            {
                description = CatalogBuilder.BuildDescription(catalog, hotel),
                latitude = hotel.Latitude,
                longitude = hotel.Longitude,
                address = region.Name,
                place = region.Name,
                phone = "",
                site = "",
                build = "2010",
                repair = "2020",
                square = "10000"
            }
        };
    }

    private static object MealDto(MealItem meal) => new
    {
        id = meal.Id,
        name = meal.Name,
        fullName = meal.FullName,
        russianName = meal.RussianName,
        fullRussianName = meal.FullRussianName
    };

    private static string PhotoUrl(HttpContext http, string fileName) =>
        $"{http.Request.Scheme}://{http.Request.Host}/photos/{fileName}";

    private static bool IsSafePhotoName(string fileName) =>
        !string.IsNullOrWhiteSpace(fileName)
        && fileName.IndexOfAny(['/', '\\']) < 0
        && !fileName.Contains("..", StringComparison.Ordinal)
        && fileName == Path.GetFileName(fileName);

    private static IResult Guard(HttpContext http, MinuteRateLimiter limiter, int limit, string token, Func<IResult> next)
    {
        if (!AuthGuard.IsAuthorized(http.Request, token))
            return Results.Json(new { error = "Требуется авторизация" }, statusCode: 401);
        if (!limiter.TryAcquire(limit, out var retry))
        {
            http.Response.Headers.RetryAfter = retry.ToString(CultureInfo.InvariantCulture);
            return Results.Json(new { error = "Превышен лимит запросов" }, statusCode: 429);
        }

        return next();
    }

    private static IResult AuthOr(HttpContext http, string token, Func<IResult> next)
    {
        if (!AuthGuard.IsAuthorized(http.Request, token))
            return Results.Json(new { error = "Требуется авторизация" }, statusCode: 401);
        return next();
    }

    private static bool TryParseSearch(HttpContext http, CatalogSnapshot catalog, TimeProvider clock, out SearchQuery? query, out IResult? error)
    {
        query = null;
        error = null;
        if (!TryRequiredInt(http, "departureId", out var departureId, out error)) return false;
        if (!TryRequiredInt(http, "countryId", out var countryId, out error)) return false;
        if (!TryRequiredDate(http, "dateFrom", out var dateFrom, out error)) return false;
        if (!TryRequiredDate(http, "dateTo", out var dateTo, out error)) return false;
        if (!TryRequiredInt(http, "nightsFrom", out var nightsFrom, out error)) return false;
        if (!TryRequiredInt(http, "nightsTo", out var nightsTo, out error)) return false;
        if (!TryRequiredInt(http, "adults", out var adults, out error)) return false;
        if (!TryRequiredString(http, "currency", out var currency, out error)) return false;
        if (!TryRequiredBool(http, "onlyCharter", out var onlyCharter, out error)) return false;

        if (!catalog.DeparturesById.ContainsKey(departureId) || !catalog.CountriesById.ContainsKey(countryId))
        {
            error = Results.Json(new { error = "Неизвестный город вылета или страна" }, statusCode: 400);
            return false;
        }

        if (dateTo < dateFrom || dateTo.DayNumber - dateFrom.DayNumber > 21)
        {
            error = Results.Json(new { error = "Некорректный диапазон дат" }, statusCode: 400);
            return false;
        }

        if (nightsFrom < 1 || nightsTo > 28 || nightsFrom > nightsTo || nightsTo - nightsFrom > 10)
        {
            error = Results.Json(new { error = "Некорректный диапазон ночей" }, statusCode: 400);
            return false;
        }

        if (adults < 1 || adults > 6)
        {
            error = Results.Json(new { error = "Некорректное число взрослых" }, statusCode: 400);
            return false;
        }

        var childs = ParseIntList(http, "childs");
        if (childs.Count > 3 || childs.Any(a => a < 0 || a > 17))
        {
            error = Results.Json(new { error = "Некорректный список детей" }, statusCode: 400);
            return false;
        }

        var hotelIds = ParseIntList(http, "hotelIds");
        if (hotelIds.Count > 30)
        {
            error = Results.Json(new { error = "Слишком много отелей" }, statusCode: 400);
            return false;
        }

        if (!TryOptionalInt(http, "meal", out var meal, out error)) return false;
        if (!TryOptionalInt(http, "hotelCategory", out var hotelCategory, out error)) return false;
        if (!TryOptionalInt(http, "hotelRating", out var hotelRating, out error)) return false;
        if (!TryOptionalInt(http, "arrivalId", out var arrivalId, out error)) return false;
        if (!TryOptionalInt(http, "priceFrom", out var priceFrom, out error)) return false;
        if (!TryOptionalInt(http, "priceTo", out var priceTo, out error)) return false;
        var onlyDirect = false;
        if (http.Request.Query.ContainsKey("onlyDirect")
            && !TryRequiredBool(http, "onlyDirect", out onlyDirect, out error))
            return false;

        query = new SearchQuery
        {
            DepartureId = departureId,
            CountryId = countryId,
            DateFrom = dateFrom,
            DateTo = dateTo,
            NightsFrom = nightsFrom,
            NightsTo = nightsTo,
            Adults = adults,
            ChildAges = childs,
            Meal = meal,
            HotelCategory = hotelCategory,
            HotelTypes = NullIfEmpty(ParseIntList(http, "hotelTypes")),
            HotelIds = NullIfEmpty(hotelIds),
            HotelServices = NullIfEmpty(ParseIntList(http, "hotelServices")),
            HotelRating = hotelRating,
            ArrivalId = arrivalId,
            RegionIds = NullIfEmpty(ParseIntList(http, "regionIds")),
            SubregionIds = NullIfEmpty(ParseIntList(http, "subregionIds")),
            OperatorIds = NullIfEmpty(ParseIntList(http, "operatorIds")),
            PriceFrom = priceFrom,
            PriceTo = priceTo,
            Currency = currency,
            OnlyCharter = onlyCharter,
            OnlyDirect = onlyDirect
        };
        return true;
    }

    private static IReadOnlyList<int>? NullIfEmpty(IReadOnlyList<int> items) => items.Count == 0 ? null : items;

    private static List<int> ParseIntList(HttpContext http, string name)
    {
        var result = new List<int>();
        if (!http.Request.Query.TryGetValue(name, out var values))
            return result;
        foreach (var raw in values)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                    result.Add(value);
            }
        }

        return result;
    }

    private static bool TryRequiredInt(HttpContext http, string name, out int value, out IResult? error)
    {
        value = 0;
        error = null;
        if (!http.Request.Query.TryGetValue(name, out var raw) || !int.TryParse(raw.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            error = Results.Json(new { error = "Отсутствует или неверен параметр " + name }, statusCode: 400);
            return false;
        }

        return true;
    }

    private static bool TryOptionalInt(HttpContext http, string name, out int? value, out IResult? error)
    {
        value = null;
        error = null;
        if (!http.Request.Query.ContainsKey(name))
            return true;
        if (!TryRequiredInt(http, name, out var parsed, out error))
            return false;
        value = parsed;
        return true;
    }

    private static bool TryOptionalDouble(HttpContext http, string name, out double? value, out IResult? error)
    {
        value = null;
        error = null;
        if (!http.Request.Query.ContainsKey(name))
            return true;
        if (!double.TryParse(http.Request.Query[name], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            error = Results.Json(new { error = "Некорректный параметр " + name }, statusCode: 400);
            return false;
        }

        value = parsed;
        return true;
    }

    private static bool TryRequiredBool(HttpContext http, string name, out bool value, out IResult? error)
    {
        value = false;
        error = null;
        if (!http.Request.Query.TryGetValue(name, out var raw))
        {
            error = Results.Json(new { error = "Отсутствует параметр " + name }, statusCode: 400);
            return false;
        }

        var text = raw.ToString();
        if (bool.TryParse(text, out value))
            return true;
        if (text is "1" or "0")
        {
            value = text == "1";
            return true;
        }

        error = Results.Json(new { error = "Некорректный параметр " + name }, statusCode: 400);
        return false;
    }

    private static bool TryRequiredString(HttpContext http, string name, out string value, out IResult? error)
    {
        value = string.Empty;
        error = null;
        if (!http.Request.Query.TryGetValue(name, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            error = Results.Json(new { error = "Отсутствует параметр " + name }, statusCode: 400);
            return false;
        }

        value = raw.ToString();
        return true;
    }

    private static bool TryRequiredDate(HttpContext http, string name, out DateOnly value, out IResult? error)
    {
        value = default;
        error = null;
        if (!http.Request.Query.TryGetValue(name, out var raw)
            || !DateOnly.TryParseExact(raw.ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value))
        {
            error = Results.Json(new { error = "Некорректная дата " + name }, statusCode: 400);
            return false;
        }

        return true;
    }
}

internal static class TourDtoExtensions
{
    public static object WithOperator(this object dto, Catalog.OperatorItem op)
    {
        // Анонимный тип уже содержит поля; оператор добавляется отдельным словарём в вызывающем коде при необходимости.
        var dict = new Dictionary<string, object?>();
        foreach (var prop in dto.GetType().GetProperties())
        {
            var name = prop.Name == "operator_" ? "operator" : prop.Name;
            dict[name] = prop.GetValue(dto);
        }

        dict["operator"] = new { id = op.Id, name = op.Name, fullName = op.FullName, russianName = op.RussianName };
        return dict;
    }
}
