using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.Application.Conversations;

/// <summary>
/// Свой, свободный и чужой клиент. Свободный: ни одна заявка не закреплена
/// за действующим менеджером, как ClientAccessPolicy.IsFreeClient.
/// </summary>
public static class ChatClientPicture
{
    public static bool IsActiveManager(IdentityUserLookup summary) =>
        summary.Status == IdentityLookupStatus.Found
        && summary.Role == AppRoles.Manager
        && !summary.IsBlocked;

    public static bool IsOwnClient(Guid viewerId, IReadOnlyList<ClientBookingSnapshot> bookings) =>
        bookings.Any(booking => booking.AssignedManagerId == viewerId);

    public static bool IsFreeClient(
        IReadOnlyList<ClientBookingSnapshot> bookings,
        IReadOnlyDictionary<Guid, IdentityUserLookup> managers)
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

    public static ChatClientRelation Relate(
        Guid viewerId,
        IReadOnlyCollection<Guid> ownClients,
        IReadOnlyList<ClientBookingSnapshot> bookings,
        IReadOnlyDictionary<Guid, IdentityUserLookup> managers)
    {
        var clientId = bookings.Count > 0
            ? bookings[0].ClientId
            : ownClients.FirstOrDefault();
        return Relate(viewerId, clientId, ownClients, bookings, managers);
    }

    public static ChatClientRelation Relate(
        Guid viewerId,
        Guid clientId,
        IReadOnlyCollection<Guid> ownClients,
        IReadOnlyList<ClientBookingSnapshot> bookings,
        IReadOnlyDictionary<Guid, IdentityUserLookup> managers)
    {
        if ((clientId != Guid.Empty && ownClients.Contains(clientId)) || IsOwnClient(viewerId, bookings))
            return ChatClientRelation.Own;

        return IsFreeClient(bookings, managers) ? ChatClientRelation.Free : ChatClientRelation.Foreign;
    }
}
