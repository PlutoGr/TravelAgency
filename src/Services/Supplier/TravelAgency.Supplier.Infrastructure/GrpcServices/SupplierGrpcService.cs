using System.Globalization;
using Grpc.Core;
using TravelAgency.Contracts.Grpc.Supplier;
using TravelAgency.Supplier.Application.Search;

namespace TravelAgency.Supplier.Infrastructure.GrpcServices;

public sealed class SupplierGrpcService(ISearchService search) : SupplierService.SupplierServiceBase
{
    public const int MaxHotelIds = 100;

    public override async Task<GetOfferSnapshotResponse> GetOfferSnapshot(
        GetOfferSnapshotRequest request,
        ServerCallContext context)
    {
        if (!Guid.TryParse(request.OfferId, out var offerId) || offerId == Guid.Empty)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "offer_id is invalid."));

        Guid? userId = null;
        if (!string.IsNullOrEmpty(request.UserId))
        {
            if (!Guid.TryParse(request.UserId, out var parsedUser) || parsedUser == Guid.Empty)
                throw new RpcException(new Status(StatusCode.InvalidArgument, "user_id is invalid."));
            userId = parsedUser;
        }

        OfferSnapshotLookup lookup;
        try
        {
            lookup = await search.GetOfferSnapshotAsync(
                offerId,
                request.Actualize,
                request.Adults,
                request.ChildAges.ToArray(),
                context.CancellationToken,
                userId);
        }
        catch (TravelAgency.Supplier.Application.Exceptions.AppValidationException ex)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, ex.Message));
        }

        var response = new GetOfferSnapshotResponse
        {
            Status = lookup.Status switch
            {
                OfferSnapshotLookupStatus.NotFound => GetOfferSnapshotResponse.Types.Status.NotFound,
                OfferSnapshotLookupStatus.Expired => GetOfferSnapshotResponse.Types.Status.Expired,
                OfferSnapshotLookupStatus.NotAvailable => GetOfferSnapshotResponse.Types.Status.NotAvailable,
                _ => GetOfferSnapshotResponse.Types.Status.Ok
            }
        };

        if (lookup.Snapshot is { } snapshot)
            response.Snapshot = Map(snapshot);

        return response;
    }

    public override async Task<GetHotelSummariesResponse> GetHotelSummaries(
        GetHotelSummariesRequest request,
        ServerCallContext context)
    {
        if (request.HotelIds.Count > MaxHotelIds)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "At most 100 hotel ids."));

        var ids = new List<Guid>(request.HotelIds.Count);
        foreach (var raw in request.HotelIds)
        {
            if (!Guid.TryParse(raw, out var id) || id == Guid.Empty)
                throw new RpcException(new Status(StatusCode.InvalidArgument, "hotel_id is invalid."));
            ids.Add(id);
        }

        var hotels = await search.GetHotelSummariesAsync(ids, context.CancellationToken);
        var response = new GetHotelSummariesResponse();
        foreach (var hotel in hotels)
        {
            response.Hotels.Add(new HotelSummary
            {
                HotelId = hotel.HotelId.ToString(),
                Name = hotel.Name,
                Country = hotel.Country,
                Resort = hotel.Resort,
                Stars = hotel.Stars
            });
        }

        return response;
    }

    private static OfferSnapshot Map(OfferSnapshotData snapshot)
    {
        var message = new OfferSnapshot
        {
            SchemaVersion = snapshot.SchemaVersion,
            OfferId = snapshot.OfferId.ToString(),
            Hotel = new HotelSummary
            {
                HotelId = snapshot.Hotel.HotelId.ToString(),
                Name = snapshot.Hotel.Name,
                Country = snapshot.Hotel.Country,
                Resort = snapshot.Hotel.Resort,
                Stars = snapshot.Hotel.Stars
            },
            DepartureCity = snapshot.DepartureCity,
            DepartureDate = snapshot.DepartureDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ReturnDate = snapshot.ReturnDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Nights = snapshot.Nights,
            Adults = snapshot.Adults,
            RoomName = snapshot.RoomName,
            MealCode = snapshot.MealCode,
            MealName = snapshot.MealName,
            FlightIncluded = snapshot.FlightIncluded,
            PriceRub = snapshot.PriceRub,
            PriceOriginal = snapshot.PriceOriginal ?? string.Empty,
            CurrencyOriginal = snapshot.CurrencyOriginal ?? string.Empty,
            HotelAvailability = snapshot.HotelAvailability,
            FlightAvailability = snapshot.FlightAvailability,
            InstantConfirm = snapshot.InstantConfirm,
            PriceConfirmed = snapshot.PriceConfirmed,
            ReceivedAt = snapshot.ReceivedAt.UtcDateTime.ToString("o", CultureInfo.InvariantCulture),
            ActualizedAt = snapshot.ActualizedAt?.UtcDateTime.ToString("o", CultureInfo.InvariantCulture) ?? string.Empty,
            Staff = new StaffInfo
            {
                SourceCode = snapshot.Source.Code,
                SourceName = snapshot.Source.Name,
                OperatorCode = snapshot.Operator.Code,
                OperatorName = snapshot.Operator.Name,
                SourceOfferRef = snapshot.SourceOfferRef,
                SourceTourUrl = snapshot.SourceTourUrl ?? string.Empty
            }
        };
        message.ChildAges.AddRange(snapshot.ChildAges);
        foreach (var flight in snapshot.Flights)
        {
            message.Flights.Add(new Flight
            {
                Direction = flight.Direction,
                Carrier = flight.Carrier,
                Number = flight.FlightNumber,
                FromAirport = flight.FromAirport,
                ToAirport = flight.ToAirport,
                DepartsAtLocal = flight.DepartsAtLocal.ToString("o", CultureInfo.InvariantCulture),
                ArrivesAtLocal = flight.ArrivesAtLocal.ToString("o", CultureInfo.InvariantCulture)
            });
        }

        foreach (var surcharge in snapshot.Surcharges)
        {
            message.Surcharges.Add(new Surcharge
            {
                Name = surcharge.Name,
                AmountRub = surcharge.Amount.ToString(CultureInfo.InvariantCulture)
            });
        }

        return message;
    }
}
