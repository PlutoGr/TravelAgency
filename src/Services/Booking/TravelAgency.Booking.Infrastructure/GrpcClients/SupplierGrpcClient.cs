using System.Globalization;
using Grpc.Core;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.Exceptions;
using TravelAgency.Contracts.Grpc.Supplier;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Infrastructure.GrpcServices;

namespace TravelAgency.Booking.Infrastructure.GrpcClients;

public sealed class SupplierGrpcClient : ISupplierGrpcClient
{
    private readonly SupplierService.SupplierServiceClient _client;
    private readonly IGrpcAuthCallOptionsFactory _callOptionsFactory;
    private readonly ICurrentUserService _currentUser;

    public SupplierGrpcClient(
        SupplierService.SupplierServiceClient client,
        IGrpcAuthCallOptionsFactory callOptionsFactory,
        ICurrentUserService currentUser)
    {
        _client = client;
        _callOptionsFactory = callOptionsFactory;
        _currentUser = currentUser;
    }

    public async Task<OfferSnapshotResult> GetOfferSnapshotAsync(
        Guid offerId,
        bool actualize,
        int adults,
        IReadOnlyList<int> childAges,
        CancellationToken ct = default)
    {
        var request = new GetOfferSnapshotRequest
        {
            OfferId = offerId.ToString(),
            Actualize = actualize,
            Adults = adults,
            UserId = _currentUser.UserId.ToString()
        };
        request.ChildAges.AddRange(childAges);

        try
        {
            var response = await _client.GetOfferSnapshotAsync(request, _callOptionsFactory.Create(ct));
            return response.Status switch
            {
                GetOfferSnapshotResponse.Types.Status.NotFound => OfferSnapshotResult.NotFound(),
                GetOfferSnapshotResponse.Types.Status.Expired => OfferSnapshotResult.Expired(),
                GetOfferSnapshotResponse.Types.Status.NotAvailable =>
                    OfferSnapshotResult.NotAvailable(response.Snapshot is null ? null : Map(response.Snapshot)),
                _ => response.Snapshot is null
                    ? OfferSnapshotResult.NotFound()
                    : OfferSnapshotResult.Ok(Map(response.Snapshot))
            };
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
        {
            throw new BadRequestException(ex.Status.Detail);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            throw new UpstreamUnavailableException();
        }
    }

    public async Task<IReadOnlyList<OfferHotelData>> GetHotelSummariesAsync(
        IReadOnlyCollection<Guid> hotelIds,
        CancellationToken ct = default)
    {
        if (hotelIds.Count == 0)
            return [];

        var request = new GetHotelSummariesRequest();
        foreach (var hotelId in hotelIds.Where(id => id != Guid.Empty).Distinct().Take(100))
            request.HotelIds.Add(hotelId.ToString());

        if (request.HotelIds.Count == 0)
            return [];

        try
        {
            var response = await _client.GetHotelSummariesAsync(request, _callOptionsFactory.Create(ct));
            return response.Hotels
                .Where(hotel => Guid.TryParse(hotel.HotelId, out _))
                .Select(hotel => new OfferHotelData(
                    Guid.Parse(hotel.HotelId),
                    hotel.Name,
                    hotel.Country,
                    hotel.Resort,
                    hotel.Stars))
                .ToList();
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            throw new UpstreamUnavailableException();
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
        {
            throw new BadRequestException(ex.Status.Detail);
        }
    }

    private static OfferSnapshotData Map(OfferSnapshot snapshot) =>
        new(
            snapshot.SchemaVersion,
            Guid.Parse(snapshot.OfferId),
            new OfferHotelData(
                Guid.Parse(snapshot.Hotel.HotelId),
                snapshot.Hotel.Name,
                snapshot.Hotel.Country,
                snapshot.Hotel.Resort,
                snapshot.Hotel.Stars),
            snapshot.DepartureCity,
            DateOnly.Parse(snapshot.DepartureDate, CultureInfo.InvariantCulture),
            DateOnly.Parse(snapshot.ReturnDate, CultureInfo.InvariantCulture),
            snapshot.Nights,
            snapshot.Adults,
            snapshot.ChildAges.ToArray(),
            snapshot.RoomName,
            snapshot.MealCode,
            snapshot.MealName,
            snapshot.FlightIncluded,
            snapshot.Flights.Select(f => new OfferFlightData(
                f.Direction, f.Carrier, f.Number, f.FromAirport, f.ToAirport, f.DepartsAtLocal, f.ArrivesAtLocal)).ToList(),
            snapshot.PriceRub,
            string.IsNullOrWhiteSpace(snapshot.PriceOriginal) ? null : snapshot.PriceOriginal,
            string.IsNullOrWhiteSpace(snapshot.CurrencyOriginal) ? null : snapshot.CurrencyOriginal,
            snapshot.Surcharges.Select(s => new OfferSurchargeData(s.Name, s.AmountRub)).ToList(),
            snapshot.HotelAvailability,
            snapshot.FlightAvailability,
            snapshot.InstantConfirm,
            snapshot.PriceConfirmed,
            snapshot.ReceivedAt,
            string.IsNullOrWhiteSpace(snapshot.ActualizedAt) ? null : snapshot.ActualizedAt,
            new OfferStaffData(
                snapshot.Staff.SourceCode,
                snapshot.Staff.SourceName,
                snapshot.Staff.OperatorCode,
                snapshot.Staff.OperatorName,
                snapshot.Staff.SourceOfferRef,
                string.IsNullOrWhiteSpace(snapshot.Staff.SourceTourUrl) ? null : snapshot.Staff.SourceTourUrl));
}
