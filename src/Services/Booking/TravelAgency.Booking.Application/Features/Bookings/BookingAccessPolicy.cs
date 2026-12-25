using TravelAgency.Booking.Application.Exceptions;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.Application.Features.Bookings;

/// <summary>
/// Права 1, 3 и 4 на заявках. Администратор проходит каждую проверку права.
/// Своя заявка менеджеру доступна всегда. Очередь сначала берут, потом ведут.
/// </summary>
public static class BookingAccessPolicy
{
    public const string QueueForbidden = "Очередь заявок доступна только с правом брать заявки из очереди.";
    public const string ViewForbidden = "Недостаточно прав, чтобы открыть эту заявку.";
    public const string ManageForbidden = "Недостаточно прав, чтобы вести эту заявку.";
    public const string TakeForbidden = "Взять можно только заявку из очереди и только с правом брать заявки из очереди.";

    public static bool IsStaff(ICurrentUserService user) =>
        user.Role is AppRoles.Manager or AppRoles.Admin;

    public static bool HasRight(ICurrentUserService user, string code) =>
        user.Role == AppRoles.Admin
        || (user.Rights is not null && user.Rights.Contains(code));

    public static bool CanView(ICurrentUserService user, BookingEntity booking)
    {
        if (user.Role == AppRoles.Client)
            return booking.ClientId == user.UserId;
        if (!IsStaff(user))
            return false;
        if (booking.AssignedManagerId == user.UserId)
            return true;
        if (booking.AssignedManagerId is null)
            return HasRight(user, ManagerRights.TakeQueue);
        return HasRight(user, ManagerRights.OthersClients);
    }

    public static bool CanManage(ICurrentUserService user, BookingEntity booking)
    {
        if (!IsStaff(user))
            return false;
        if (booking.AssignedManagerId == user.UserId)
            return true;
        if (booking.AssignedManagerId is null)
            return false;
        return HasRight(user, ManagerRights.ManageForeignBookings);
    }

    public static void EnsureCanView(ICurrentUserService user, BookingEntity booking)
    {
        if (user.Role == AppRoles.Client)
        {
            if (booking.ClientId != user.UserId)
                throw new ForbiddenException("Clients can only view their own bookings.");
            return;
        }

        if (!CanView(user, booking))
            throw new ForbiddenException(ViewForbidden);
    }

    public static void EnsureCanManage(ICurrentUserService user, BookingEntity booking)
    {
        if (!CanManage(user, booking))
            throw new ForbiddenException(ManageForbidden);
    }

    public static void EnsureCanListQueue(ICurrentUserService user)
    {
        if (!HasRight(user, ManagerRights.TakeQueue))
            throw new ForbiddenException(QueueForbidden);
    }

    public static void EnsureCanTake(ICurrentUserService user, BookingEntity booking)
    {
        if (!IsStaff(user) || !HasRight(user, ManagerRights.TakeQueue))
            throw new ForbiddenException(TakeForbidden);
        if (booking.AssignedManagerId is Guid assigned && assigned != user.UserId)
            throw new ForbiddenException(TakeForbidden);
    }
}
