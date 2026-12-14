using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.DTOs;

namespace TravelAgency.Chat.Application.Access;

/// <summary>
/// Шапка клиента: менеджер самой поздней по дате создания заявки,
/// которая не закрыта и не отменена и у которой есть ответственный.
/// Иначе «Турагентство».
/// </summary>
public static class ConversationHeaderSelector
{
    public const string AgencyTitle = "Турагентство";

    private static readonly HashSet<string> InactiveStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Closed",
        "Cancelled"
    };

    public static Guid? SelectManagerId(IEnumerable<ClientBookingSnapshot> bookings)
    {
        return bookings
            .Where(booking => booking.AssignedManagerId is Guid id && id != Guid.Empty)
            .Where(booking => !InactiveStatuses.Contains(booking.Status ?? string.Empty))
            .OrderByDescending(booking => booking.CreatedAtUtc)
            .ThenByDescending(booking => booking.BookingId)
            .Select(booking => booking.AssignedManagerId)
            .FirstOrDefault();
    }

    public static ConversationHeaderDto Describe(Guid? managerId, string? managerName)
    {
        if (managerId is not Guid id || id == Guid.Empty)
            return new ConversationHeaderDto(AgencyTitle, null, null);

        var name = string.IsNullOrWhiteSpace(managerName) ? null : managerName.Trim();
        return new ConversationHeaderDto(name ?? AgencyTitle, id, name);
    }
}
