using MediatR;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.Exceptions;
using TravelAgency.Booking.Application.Features.Bookings;
using TravelAgency.Booking.Application.Mapping;
using TravelAgency.Booking.Domain.Interfaces;

namespace TravelAgency.Booking.Application.Features.Bookings.Queries.GetBookingById;

public sealed class GetBookingByIdQueryHandler(
    ICurrentUserService currentUser,
    IBookingRepository bookingRepository,
    IIdentityGrpcClient identityGrpcClient)
    : IRequestHandler<GetBookingByIdQuery, BookingDto>
{
    public async Task<BookingDto> Handle(GetBookingByIdQuery query, CancellationToken cancellationToken)
    {
        var booking = await bookingRepository.GetByIdAsync(query.BookingId, cancellationToken)
            ?? throw new NotFoundException($"Booking '{query.BookingId}' was not found.");

        BookingAccessPolicy.EnsureCanView(currentUser, booking);

        return await BookingView.ForViewerAsync(
            booking, currentUser.Role, identityGrpcClient, cancellationToken);
    }
}
