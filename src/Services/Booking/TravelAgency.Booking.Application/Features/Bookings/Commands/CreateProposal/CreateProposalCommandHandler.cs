using MediatR;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.Exceptions;
using TravelAgency.Booking.Application.Features.Bookings;
using TravelAgency.Booking.Application.Mapping;
using TravelAgency.Booking.Domain.Interfaces;
using TravelAgency.Booking.Domain.ValueObjects;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Booking.Application.Features.Bookings.Commands.CreateProposal;

public sealed class CreateProposalCommandHandler(
    ICurrentUserService currentUser,
    IBookingRepository bookingRepository,
    ICatalogGrpcClient catalogGrpcClient,
    IOutboxMessageRepository outboxRepository,
    IUnitOfWork unitOfWork)
    : IRequestHandler<CreateProposalCommand, ProposalDto>
{
    public async Task<ProposalDto> Handle(CreateProposalCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.Role != AppRoles.Manager && currentUser.Role != AppRoles.Admin)
            throw new ForbiddenException("Only managers or admins can create proposals.");

        var booking = await bookingRepository.GetByIdAsync(command.BookingId, cancellationToken)
            ?? throw new NotFoundException($"Booking '{command.BookingId}' was not found.");

        BookingAccessPolicy.EnsureCanManage(currentUser, booking);

        TourSnapshot snapshot;
        if (booking.SubjectKind == Domain.Entities.SubjectKinds.Offer || booking.TourId is null)
        {
            snapshot = SnapshotFromOffer(booking);
        }
        else if (booking.SubjectSnapshot is { TourRemoved: true } saved)
        {
            snapshot = SnapshotFromSavedTour(booking, saved);
        }
        else
        {
            try
            {
                var snapshotDto = await catalogGrpcClient.GetTourSnapshotForExistingBookingAsync(
                    booking.TourId.Value, cancellationToken);

                snapshot = new TourSnapshot(
                    snapshotDto.TourId,
                    snapshotDto.Title,
                    snapshotDto.Description,
                    snapshotDto.Price,
                    snapshotDto.Currency,
                    snapshotDto.DurationDays,
                    snapshotDto.SnapshotTakenAt);
            }
            catch (TourUnavailableException) when (booking.SubjectSnapshot is not null)
            {
                snapshot = SnapshotFromSavedTour(booking, booking.SubjectSnapshot);
            }
        }

        booking.AddProposal(currentUser.UserId, snapshot, command.Request.Notes);

        foreach (var msg in booking.OutboxMessages)
            outboxRepository.Stage(msg);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var proposal = booking.Proposals.Last();
        return proposal.ToDto();
    }

    private static TourSnapshot SnapshotFromSavedTour(
        Domain.Entities.Booking booking,
        Domain.Entities.BookingSubjectSnapshot saved) =>
        new(
            booking.TourId ?? booking.Id,
            saved.Title,
            saved.Description,
            saved.Price,
            saved.Currency,
            saved.DurationDays,
            saved.CreatedAt);

    private static TourSnapshot SnapshotFromOffer(Domain.Entities.Booking booking)
    {
        var offer = BookingMapper.PublicOfferOf(booking);
        var title = offer?.Hotel.Name ?? booking.TourTitleSnapshot ?? "Предложение";
        var price = 0m;
        if (offer is not null)
            decimal.TryParse(offer.PriceRub, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out price);

        return new TourSnapshot(
            booking.Id,
            title,
            offer is null ? string.Empty : $"{offer.DepartureCity}, {offer.RoomName}, {offer.MealName}",
            price,
            "RUB",
            offer?.Nights ?? booking.TourDurationDaysSnapshot ?? 0,
            DateTime.UtcNow);
    }
}
