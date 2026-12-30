using System.Text.Json;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.ValueObjects;

namespace TravelAgency.Booking.Application.Mapping;

public static class BookingMapper
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static BookingDto ToDto(
        this Domain.Entities.Booking booking,
        string? clientName = null,
        string? clientEmail = null,
        string? clientPhone = null,
        string? assignedManagerName = null,
        bool includeAssignmentHistory = false,
        bool includeStaff = false) =>
        new(
            booking.Id,
            booking.ClientId,
            booking.TourId,
            booking.Comment,
            booking.Status,
            booking.CreatedAt,
            booking.UpdatedAt,
            booking.Proposals.Select(p => p.ToDto()).ToList().AsReadOnly(),
            clientName,
            clientEmail,
            clientPhone,
            booking.AssignedManagerId,
            booking.AssignedAt,
            assignedManagerName,
            includeAssignmentHistory
                ? booking.AssignmentHistory
                    .OrderBy(h => h.ChangedAt)
                    .ThenBy(h => h.Id)
                    .Select(h => new BookingAssignmentHistoryDto(
                        h.Id,
                        h.PreviousManagerId,
                        h.NewManagerId,
                        h.ChangedByUserId,
                        h.ChangedAt,
                        h.Comment))
                    .ToList()
                : null,
            SubjectOf(booking),
            PublicOfferOf(booking),
            includeStaff ? StaffOf(booking) : null);

    public static BookingSubjectDto SubjectOf(Domain.Entities.Booking booking)
    {
        if (booking.SubjectKind == SubjectKinds.Offer && booking.OfferSnapshot is { } snapshot)
        {
            var offer = JsonSerializer.Deserialize<OfferSnapshotPublicDto>(snapshot.PublicJson, Json);
            return new BookingSubjectDto(
                SubjectKinds.Offer,
                offer?.Hotel.Name ?? snapshot.Title,
                offer?.DepartureDate,
                offer?.ReturnDate,
                offer?.Nights ?? snapshot.Nights);
        }

        if (booking.SubjectSnapshot is { } subject)
        {
            return new BookingSubjectDto(
                SubjectKinds.Tour,
                subject.Title,
                subject.StartDate,
                subject.EndDate,
                subject.Nights ?? subject.DurationDays,
                subject.TourRemoved,
                subject.TourRemoved ? BookingSubjectSnapshot.TourRemovedText : null);
        }

        return new BookingSubjectDto(
            SubjectKinds.Tour,
            booking.TourTitleSnapshot ?? string.Empty,
            null,
            null,
            booking.TourDurationDaysSnapshot);
    }

    public static OfferSnapshotPublicDto? PublicOfferOf(Domain.Entities.Booking booking)
    {
        if (booking.OfferSnapshot is null)
            return null;
        return JsonSerializer.Deserialize<OfferSnapshotPublicDto>(booking.OfferSnapshot.PublicJson, Json);
    }

    public static OfferSnapshotStaffDto? StaffOf(Domain.Entities.Booking booking)
    {
        if (booking.OfferSnapshot is null)
            return null;
        return JsonSerializer.Deserialize<OfferSnapshotStaffDto>(booking.OfferSnapshot.StaffJson, Json);
    }

    public static ProposalDto ToDto(this Proposal proposal) =>
        new(
            proposal.Id,
            proposal.BookingId,
            proposal.ManagerId,
            proposal.TourSnapshot.ToDto(),
            proposal.Notes,
            proposal.IsConfirmed,
            proposal.CreatedAt);

    public static FavoriteDto ToDto(this Favorite favorite) =>
        new(
            favorite.Id,
            favorite.UserId,
            favorite.TourId,
            favorite.AddedAt,
            favorite.HotelId);

    public static BookingTourSnapshotDto ToDto(this TourSnapshot snapshot) =>
        new BookingTourSnapshotDto(
            snapshot.TourId,
            snapshot.Title,
            snapshot.Description,
            snapshot.Price,
            snapshot.Currency,
            snapshot.DurationDays,
            snapshot.SnapshotTakenAt);
}
