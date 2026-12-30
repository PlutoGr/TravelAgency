using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using MediatR;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.Exceptions;
using TravelAgency.Booking.Application.Features.Bookings;
using TravelAgency.Booking.Application.Mapping;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Booking.Application.Features.Bookings.Commands.CreateBooking;

public sealed class CreateBookingCommandHandler(
    ICurrentUserService currentUser,
    IBookingRepository bookingRepository,
    ICatalogGrpcClient catalogGrpcClient,
    ISupplierGrpcClient supplierGrpcClient,
    IOutboxMessageRepository outboxRepository,
    IUnitOfWork unitOfWork,
    IIdentityGrpcClient identityGrpcClient)
    : IRequestHandler<CreateBookingCommand, BookingDto>
{
    public const string OfferExpiredMessage = "предложение устарело, повторите поиск";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<BookingDto> Handle(CreateBookingCommand command, CancellationToken cancellationToken)
    {
        if (command.Request.OfferId is Guid offerId && offerId != Guid.Empty)
            return await CreateOfferBookingAsync(command, offerId, cancellationToken);

        return await CreateTourBookingAsync(command, cancellationToken);
    }

    private async Task<BookingDto> CreateTourBookingAsync(CreateBookingCommand command, CancellationToken cancellationToken)
    {
        var tourId = command.Request.TourId!.Value;
        var snapshot = await catalogGrpcClient.GetTourSnapshotAsync(tourId, cancellationToken);

        var preferredManagerId = await bookingRepository.GetPreferredManagerIdAsync(
            currentUser.UserId, cancellationToken);
        var assignedManagerId = await ConfirmManagerRoleAsync(preferredManagerId, cancellationToken);

        var booking = Domain.Entities.Booking.Create(
            currentUser.UserId,
            tourId,
            command.Request.Comment,
            assignedManagerId);
        booking.RememberTourSnapshot(snapshot.Title, snapshot.DurationDays);
        booking.AttachSubjectSnapshot(BookingSubjectSnapshot.Create(
            booking.Id,
            snapshot.Title,
            snapshot.StartDate,
            snapshot.EndDate,
            snapshot.Nights ?? snapshot.DurationDays,
            snapshot.Country,
            snapshot.Description,
            snapshot.Price,
            snapshot.Currency,
            snapshot.DurationDays,
            DateTime.UtcNow));

        bookingRepository.Stage(booking);

        outboxRepository.Stage(OutboxMessage.Create(
            BookingCreatedPayload.EventType,
            BookingCreatedPayload.Serialize(booking)));

        if (booking.AssignedManagerId is Guid managerId)
        {
            outboxRepository.Stage(BookingManagerAssigned.CreateMessage(
                booking.Id, null, managerId, currentUser.UserId));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var managerName = await BookingView.ResolveManagerNameAsync(
            booking.AssignedManagerId, identityGrpcClient, cancellationToken);

        return booking.ToDto(assignedManagerName: managerName);
    }

    private async Task<BookingDto> CreateOfferBookingAsync(
        CreateBookingCommand command,
        Guid offerId,
        CancellationToken cancellationToken)
    {
        var adults = command.Request.Party?.Adults ?? 0;
        var childAges = command.Request.Party?.ChildAges ?? [];
        var result = await supplierGrpcClient.GetOfferSnapshotAsync(
            offerId, actualize: true, adults, childAges, cancellationToken);

        if (result.Status is OfferSnapshotStatus.Expired or OfferSnapshotStatus.NotFound
            || result.Snapshot is null)
            throw new ConflictException(OfferExpiredMessage);

        var snapshot = result.Snapshot;
        if (result.Status == OfferSnapshotStatus.NotAvailable)
            snapshot = snapshot with { PriceConfirmed = false };

        var preferredManagerId = await bookingRepository.GetPreferredManagerIdAsync(
            currentUser.UserId, cancellationToken);
        var assignedManagerId = await ConfirmManagerRoleAsync(preferredManagerId, cancellationToken);

        var booking = Domain.Entities.Booking.CreateForOffer(
            currentUser.UserId,
            command.Request.Comment,
            assignedManagerId);

        var publicDto = ToPublic(snapshot);
        var staffDto = new OfferSnapshotStaffDto(
            snapshot.Staff.SourceCode,
            snapshot.Staff.SourceName,
            snapshot.Staff.OperatorCode,
            snapshot.Staff.OperatorName,
            snapshot.Staff.SourceOfferRef,
            snapshot.Staff.SourceTourUrl);
        var publicJson = JsonSerializer.Serialize(publicDto, Json);
        var staffJson = JsonSerializer.Serialize(new
        {
            priceRub = snapshot.PriceRub,
            sourceCode = staffDto.SourceCode,
            sourceName = staffDto.SourceName,
            operatorCode = staffDto.OperatorCode,
            operatorName = staffDto.OperatorName,
            sourceOfferRef = staffDto.SourceOfferRef,
            sourceTourUrl = staffDto.SourceTourUrl
        }, Json);

        DateTime? actualizedAt = null;
        if (!string.IsNullOrWhiteSpace(snapshot.ActualizedAt)
            && DateTime.TryParse(snapshot.ActualizedAt, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
            actualizedAt = parsed;

        var stored = BookingOfferSnapshot.Create(
            booking.Id,
            snapshot.SchemaVersion,
            publicJson,
            staffJson,
            snapshot.PriceConfirmed,
            actualizedAt,
            DateTime.UtcNow,
            snapshot.Hotel.Name,
            snapshot.Nights);
        booking.AttachOfferSnapshot(stored);
        bookingRepository.Stage(booking);

        outboxRepository.Stage(OutboxMessage.Create(
            BookingCreatedPayload.EventType,
            BookingCreatedPayload.Serialize(booking)));

        if (booking.AssignedManagerId is Guid managerId)
        {
            outboxRepository.Stage(BookingManagerAssigned.CreateMessage(
                booking.Id, null, managerId, currentUser.UserId));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await BookingView.ForViewerAsync(
            booking, currentUser.Role, identityGrpcClient, cancellationToken);
    }

    private static OfferSnapshotPublicDto ToPublic(OfferSnapshotData snapshot) =>
        new(
            snapshot.SchemaVersion,
            snapshot.OfferId,
            new OfferHotelDto(
                snapshot.Hotel.HotelId, snapshot.Hotel.Name, snapshot.Hotel.Country, snapshot.Hotel.Resort, snapshot.Hotel.Stars),
            snapshot.DepartureCity,
            snapshot.DepartureDate,
            snapshot.ReturnDate,
            snapshot.Nights,
            snapshot.Adults,
            snapshot.ChildAges,
            snapshot.RoomName,
            snapshot.MealCode,
            snapshot.MealName,
            snapshot.FlightIncluded,
            snapshot.Flights.Select(f => new OfferFlightDto(
                f.Direction, f.Carrier, f.Number, f.FromAirport, f.ToAirport, f.DepartsAtLocal, f.ArrivesAtLocal)).ToList(),
            snapshot.PriceRub,
            snapshot.PriceOriginal,
            snapshot.CurrencyOriginal,
            snapshot.Surcharges.Select(s => new OfferSurchargeDto(s.Name, s.AmountRub)).ToList(),
            snapshot.HotelAvailability,
            snapshot.FlightAvailability,
            snapshot.InstantConfirm,
            snapshot.PriceConfirmed,
            snapshot.ReceivedAt,
            snapshot.ActualizedAt);

    private async Task<Guid?> ConfirmManagerRoleAsync(Guid? preferredManagerId, CancellationToken cancellationToken)
    {
        if (preferredManagerId is not Guid managerId)
            return null;

        var role = await identityGrpcClient.GetUserRoleAsync(managerId, cancellationToken);
        return role.UserFound && role.Role == AppRoles.Manager && !role.IsBlocked ? managerId : null;
    }
}
