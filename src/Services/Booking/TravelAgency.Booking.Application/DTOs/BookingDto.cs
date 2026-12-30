using TravelAgency.Booking.Domain.Enums;

namespace TravelAgency.Booking.Application.DTOs;

public record BookingSubjectDto(
    string Kind,
    string Title,
    DateOnly? StartDate,
    DateOnly? EndDate,
    int? Nights,
    bool Removed = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? RemovedText = null);

public record OfferHotelDto(Guid HotelId, string Name, string Country, string Resort, int Stars);

public record OfferFlightDto(
    string Direction,
    string Carrier,
    string Number,
    string FromAirport,
    string ToAirport,
    string DepartsAtLocal,
    string ArrivesAtLocal);

public record OfferSurchargeDto(string Name, string AmountRub);

public record OfferSnapshotPublicDto(
    int SchemaVersion,
    Guid OfferId,
    OfferHotelDto Hotel,
    string DepartureCity,
    DateOnly DepartureDate,
    DateOnly ReturnDate,
    int Nights,
    int Adults,
    IReadOnlyList<int> ChildAges,
    string RoomName,
    string MealCode,
    string MealName,
    bool FlightIncluded,
    IReadOnlyList<OfferFlightDto> Flights,
    string PriceRub,
    string? PriceOriginal,
    string? CurrencyOriginal,
    IReadOnlyList<OfferSurchargeDto> Surcharges,
    string HotelAvailability,
    string FlightAvailability,
    bool InstantConfirm,
    bool PriceConfirmed,
    string ReceivedAt,
    string? ActualizedAt);

public record OfferSnapshotStaffDto(
    string SourceCode,
    string SourceName,
    string OperatorCode,
    string OperatorName,
    string SourceOfferRef,
    string? SourceTourUrl);

public record BookingDto(
    Guid Id,
    Guid ClientId,
    Guid? TourId,
    string? Comment,
    BookingStatus Status,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<ProposalDto> Proposals,
    string? ClientName = null,
    string? ClientEmail = null,
    string? ClientPhone = null,
    Guid? AssignedManagerId = null,
    DateTime? AssignedAt = null,
    string? AssignedManagerName = null,
    IReadOnlyList<BookingAssignmentHistoryDto>? AssignmentHistory = null,
    BookingSubjectDto? Subject = null,
    OfferSnapshotPublicDto? Offer = null,
    OfferSnapshotStaffDto? Staff = null);
