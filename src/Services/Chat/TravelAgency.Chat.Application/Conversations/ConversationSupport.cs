using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.Application.Conversations;

internal sealed record ManagerLabel(Guid? ManagerId, string ManagerName)
{
    public static ManagerLabel Empty { get; } = new(null, string.Empty);
}

internal sealed record ClientBookingPicture(
    ConversationHeaderDto Header,
    IReadOnlyList<ConversationBookingDto> Bookings);

/// <summary>
/// Имена, шапки и проверка заявки. Сбой Identity не прерывает чтение и запись.
/// Сбой Booking на «Моих» и счётчиках поднимается вызывающим кодом.
/// </summary>
public sealed class ConversationSupport(
    IBookingGrpcClient booking,
    IIdentityGrpcClient identity,
    IChatConversationRepository conversations)
{
    internal async Task<IReadOnlyList<Guid>> RequireManagerClientsAsync(Guid managerId, CancellationToken ct)
    {
        var listed = await booking.ListManagerClientIdsAsync(managerId, ct);
        if (listed is not { Status: RemoteCallStatus.Ok })
            throw new ServiceUnavailableException("Сервис заявок недоступен.");

        return listed.Items;
    }

    internal async Task<IReadOnlyDictionary<Guid, ManagerLabel>> LabelsAsync(
        IReadOnlyCollection<Guid> clientIds,
        bool bookingRequired,
        CancellationToken ct)
    {
        if (clientIds.Count == 0)
            return new Dictionary<Guid, ManagerLabel>();

        var remote = await booking.GetClientBookingsAsync(clientIds, ct);
        if (remote is not { Status: RemoteCallStatus.Ok })
        {
            if (bookingRequired)
                throw new ServiceUnavailableException("Сервис заявок недоступен.");

            return clientIds.ToDictionary(id => id, _ => ManagerLabel.Empty);
        }

        var byClient = remote.Items
            .GroupBy(item => item.ClientId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<ClientBookingSnapshot>)group.ToList());

        var selected = new Dictionary<Guid, Guid?>();
        var managerIds = new HashSet<Guid>();
        foreach (var clientId in clientIds.Distinct())
        {
            byClient.TryGetValue(clientId, out var rows);
            var managerId = ConversationHeaderSelector.SelectManagerId(rows ?? []);
            selected[clientId] = managerId;
            if (managerId is Guid id)
                managerIds.Add(id);
        }

        var names = await ManagerNamesAsync(managerIds, ct);
        return selected.ToDictionary(
            pair => pair.Key,
            pair => pair.Value is Guid id
                ? new ManagerLabel(id, names.GetValueOrDefault(id) ?? string.Empty)
                : ManagerLabel.Empty);
    }

    internal async Task<ClientBookingPicture> PictureAsync(Guid clientId, CancellationToken ct)
    {
        var remote = await booking.GetClientBookingsAsync([clientId], ct);
        if (remote is not { Status: RemoteCallStatus.Ok })
            return new ClientBookingPicture(ConversationHeaderSelector.Describe(null, null), []);

        var own = remote.Items.Where(item => item.ClientId == clientId).ToList();
        var managerId = ConversationHeaderSelector.SelectManagerId(own);
        string? managerName = null;
        if (managerId is Guid id)
            managerName = (await ManagerNamesAsync([id], ct)).GetValueOrDefault(id);

        var header = ConversationHeaderSelector.Describe(managerId, managerName);
        var bookings = own
            .OrderByDescending(item => item.CreatedAtUtc)
            .ThenByDescending(item => item.BookingId)
            .Select(item => new ConversationBookingDto(
                item.BookingId,
                item.Status,
                item.AssignedManagerId,
                item.CreatedAtUtc))
            .ToList();

        return new ClientBookingPicture(header, bookings);
    }

    internal async Task<IReadOnlyDictionary<Guid, string>> OverlayNamesAsync(
        IReadOnlyList<ChatConversation> items,
        CancellationToken ct)
    {
        var shown = items.ToDictionary(item => item.Id, item => item.ClientName);
        var missing = items.Where(item => string.IsNullOrEmpty(item.ClientName)).ToList();
        if (missing.Count == 0)
            return shown;

        var updates = new Dictionary<Guid, string>();
        foreach (var conversation in missing)
        {
            var lookup = await identity.GetUserAsync(conversation.ClientId, ct);
            var name = ClientNameSnapshot.FromIdentity(lookup);
            if (name.Length == 0)
                continue;

            updates[conversation.Id] = name;
            shown[conversation.Id] = name;
        }

        if (updates.Count > 0)
            await conversations.RememberClientNamesAsync(updates, ct);

        return shown;
    }

    internal async Task<string> NameForStaffMessageAsync(Guid clientId, CancellationToken ct)
    {
        var existing = await conversations.FindByClientIdAsync(clientId, ct);
        if (existing is not null && !string.IsNullOrEmpty(existing.ClientName))
            return existing.ClientName;

        var lookup = await identity.GetUserAsync(clientId, ct);
        return ClientNameSnapshot.FromIdentity(lookup);
    }

    internal async Task EnsureClientAccountAsync(Guid clientId, CancellationToken ct)
    {
        var lookup = await identity.GetUserAsync(clientId, ct);
        if (lookup.Status == IdentityLookupStatus.Unavailable)
            return;

        if (lookup.Status != IdentityLookupStatus.Found || lookup.Role != AppRoles.Client)
            throw new NotFoundException("Клиент не найден.");
    }

    internal async Task EnsureBookingOwnedByClientAsync(Guid bookingId, Guid clientId, CancellationToken ct)
    {
        var link = await booking.GetBookingClientAsync(bookingId, ct);
        if (link.Status == BookingClientStatus.Unavailable)
            throw new ServiceUnavailableException("Сервис заявок недоступен.");

        if (link.Status != BookingClientStatus.Found || link.ClientId != clientId)
            throw new BadRequestException("Заявка не относится к клиенту этого чата.");
    }

    private async Task<Dictionary<Guid, string>> ManagerNamesAsync(IEnumerable<Guid> managerIds, CancellationToken ct)
    {
        var names = new Dictionary<Guid, string>();
        foreach (var managerId in managerIds)
        {
            var lookup = await identity.GetUserAsync(managerId, ct);
            var name = ClientNameSnapshot.FromIdentity(lookup);
            if (name.Length > 0)
                names[managerId] = name;
        }

        return names;
    }
}
