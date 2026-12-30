using TravelAgency.Booking.Domain.Enums;

namespace TravelAgency.Booking.Domain.Models;

/// <summary>Заявка для шапки чата и фильтра ленты: без предложений и истории.</summary>
public sealed record BookingClientView(
    Guid Id,
    Guid ClientId,
    BookingStatus Status,
    Guid? AssignedManagerId,
    DateTime CreatedAt,
    string Title = "",
    bool TourRemoved = false,
    string SubjectKind = "tour");
