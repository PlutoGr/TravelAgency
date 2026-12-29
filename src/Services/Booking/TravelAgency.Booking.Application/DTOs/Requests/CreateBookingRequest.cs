namespace TravelAgency.Booking.Application.DTOs.Requests;

public record BookingPartyRequest(int Adults, IReadOnlyList<int>? ChildAges);

public record CreateBookingRequest(
    Guid? TourId = null,
    string? Comment = null,
    Guid? OfferId = null,
    BookingPartyRequest? Party = null);
