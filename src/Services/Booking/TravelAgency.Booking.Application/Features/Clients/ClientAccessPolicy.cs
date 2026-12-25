using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.Application.Features.Clients;

/// <summary>
/// Видимость карточки клиента и правило телефона.
/// Свободный клиент: ни одна заявка не закреплена за действующим менеджером.
/// </summary>
public static class ClientAccessPolicy
{
    public static bool IsActiveManager(UserSummary summary) =>
        summary.Role == AppRoles.Manager && !summary.IsBlocked;

    public static bool IsOwnClient(Guid viewerId, IReadOnlyList<BookingEntity> bookings) =>
        bookings.Any(booking => booking.AssignedManagerId == viewerId);

    public static bool IsFreeClient(
        IReadOnlyList<BookingEntity> bookings,
        IReadOnlyDictionary<Guid, UserSummary> managers)
    {
        foreach (var booking in bookings)
        {
            if (booking.AssignedManagerId is not Guid managerId)
                continue;
            if (managers.TryGetValue(managerId, out var summary) && IsActiveManager(summary))
                return false;
        }

        return true;
    }

    public static bool CanView(
        ICurrentUserService user,
        IReadOnlyList<BookingEntity> bookings,
        IReadOnlyDictionary<Guid, UserSummary> managers)
    {
        if (user.Role == AppRoles.Admin)
            return true;
        if (user.Role != AppRoles.Manager)
            return false;
        if (IsOwnClient(user.UserId, bookings))
            return true;
        if (IsFreeClient(bookings, managers))
            return true;
        return BookingAccessHasOthers(user);
    }

    public static bool AllowsPhone(
        ICurrentUserService user,
        IReadOnlyList<BookingEntity> bookings)
    {
        if (user.Role == AppRoles.Admin)
            return true;
        if (user.Role != AppRoles.Manager)
            return false;
        if (IsOwnClient(user.UserId, bookings))
            return true;
        return user.Rights is not null && user.Rights.Contains(ManagerRights.ForeignPhones);
    }

    private static bool BookingAccessHasOthers(ICurrentUserService user) =>
        user.Rights is not null && user.Rights.Contains(ManagerRights.OthersClients);
}
