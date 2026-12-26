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

internal sealed record PageNames(
    IReadOnlyDictionary<Guid, string> ClientNames,
    IReadOnlyDictionary<Guid, ManagerLabel> Labels);

internal sealed record ClientBookingPicture(
    ConversationHeaderDto Header,
    IReadOnlyList<ConversationBookingDto> Bookings);

/// <summary>
/// Имена, шапки и проверка заявки.
/// Сбой Identity не прерывает чтение: имена остаются пустыми.
/// Новое сообщение без ответа Identity не сохраняется.
/// Сбой Booking на «Моих» и счётчиках поднимается вызывающим кодом.
/// </summary>
public sealed class ConversationSupport(
    IBookingGrpcClient booking,
    IIdentityGrpcClient identity,
    IChatConversationRepository conversations)
{
    // Booking GetClientBookings принимает не больше 100 идентификаторов.
    internal const int BookingClientBatchSize = 100;

    internal async Task<IReadOnlyList<Guid>> RequireManagerClientsAsync(Guid managerId, CancellationToken ct)
    {
        var listed = await booking.ListManagerClientIdsAsync(managerId, ct);
        if (listed is not { Status: RemoteCallStatus.Ok })
            throw new ServiceUnavailableException("Сервис заявок недоступен.");

        return listed.Items;
    }

    internal async Task<ChatClientRelation> RelateAsync(Guid managerId, Guid clientId, CancellationToken ct)
    {
        var own = await RequireManagerClientsAsync(managerId, ct);
        if (own.Contains(clientId))
            return ChatClientRelation.Own;

        var bookings = await RequireClientBookingsAsync([clientId], ct);
        var rows = bookings.Where(item => item.ClientId == clientId).ToList();
        var managers = await RequireAssignedManagersAsync(rows, ct);
        return ChatClientPicture.Relate(managerId, clientId, own, rows, managers);
    }

    internal async Task<IReadOnlyList<Guid>> FreeClientIdsAsync(
        IReadOnlyCollection<Guid> clientIds,
        IReadOnlyCollection<Guid> ownClientIds,
        CancellationToken ct)
    {
        var candidates = clientIds.Where(id => id != Guid.Empty && !ownClientIds.Contains(id)).Distinct().ToList();
        if (candidates.Count == 0)
            return [];

        var bookings = await RequireClientBookingsAsync(candidates, ct);
        var byClient = bookings
            .GroupBy(item => item.ClientId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<ClientBookingSnapshot>)group.ToList());
        var managers = await RequireAssignedManagersAsync(bookings, ct);

        var free = new List<Guid>();
        foreach (var clientId in candidates)
        {
            byClient.TryGetValue(clientId, out var rows);
            if (ChatClientPicture.IsFreeClient(rows ?? [], managers))
                free.Add(clientId);
        }

        return free;
    }

    private async Task<IReadOnlyList<ClientBookingSnapshot>> RequireClientBookingsAsync(
        IReadOnlyCollection<Guid> clientIds,
        CancellationToken ct)
    {
        var items = new List<ClientBookingSnapshot>();
        foreach (var batch in clientIds.Where(id => id != Guid.Empty).Distinct().Chunk(BookingClientBatchSize))
        {
            var remote = await booking.GetClientBookingsAsync(batch, ct);
            if (remote is not { Status: RemoteCallStatus.Ok })
                throw new ServiceUnavailableException("Сервис заявок недоступен.");

            items.AddRange(remote.Items);
        }

        return items;
    }

    private async Task<IReadOnlyDictionary<Guid, IdentityUserLookup>> RequireAssignedManagersAsync(
        IReadOnlyList<ClientBookingSnapshot> bookings,
        CancellationToken ct)
    {
        var ids = bookings
            .Select(item => item.AssignedManagerId)
            .Where(id => id is Guid value && value != Guid.Empty)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
            return new Dictionary<Guid, IdentityUserLookup>();

        var batch = await identity.GetUsersAsync(ids, ct);
        if (batch.Status != IdentityBatchStatus.Ok)
            throw new ServiceUnavailableException("Сервис профилей недоступен.");

        var managers = new Dictionary<Guid, IdentityUserLookup>();
        foreach (var id in ids)
            managers[id] = batch.Find(id);

        return managers;
    }

    internal async Task<PageNames> DescribePageAsync(
        IReadOnlyList<ChatConversation> items,
        bool bookingRequired,
        CancellationToken ct)
    {
        var clientIds = items.Select(item => item.ClientId).Distinct().ToList();
        var managers = await SelectManagerIdsAsync(clientIds, bookingRequired, ct);

        var wanted = new HashSet<Guid>();
        foreach (var item in items)
        {
            if (string.IsNullOrEmpty(item.ClientName))
                wanted.Add(item.ClientId);
        }

        foreach (var managerId in managers.Values)
        {
            if (managerId is Guid id)
                wanted.Add(id);
        }

        var resolved = await ReadNamesAsync(wanted, ct);
        var updates = new Dictionary<Guid, string>();
        var shown = new Dictionary<Guid, string>(items.Count);
        foreach (var item in items)
        {
            if (!string.IsNullOrEmpty(item.ClientName))
            {
                shown[item.Id] = item.ClientName;
                continue;
            }

            if (resolved.TryGetValue(item.ClientId, out var name))
            {
                shown[item.Id] = name;
                updates[item.Id] = name;
            }
            else
            {
                shown[item.Id] = string.Empty;
            }
        }

        if (updates.Count > 0)
            await conversations.RememberClientNamesAsync(updates, ct);

        var labels = new Dictionary<Guid, ManagerLabel>(managers.Count);
        foreach (var (clientId, managerId) in managers)
        {
            labels[clientId] = managerId is Guid id
                ? new ManagerLabel(id, resolved.GetValueOrDefault(id) ?? string.Empty)
                : ManagerLabel.Empty;
        }

        return new PageNames(shown, labels);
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

        var resolved = await ReadNamesAsync(missing.Select(item => item.ClientId).Distinct().ToList(), ct);
        var updates = new Dictionary<Guid, string>();
        foreach (var conversation in missing)
        {
            if (!resolved.TryGetValue(conversation.ClientId, out var name))
                continue;

            updates[conversation.Id] = name;
            shown[conversation.Id] = name;
        }

        if (updates.Count > 0)
            await conversations.RememberClientNamesAsync(updates, ct);

        return shown;
    }

    internal async Task<string> LookupClientNameAsync(Guid clientId, CancellationToken ct)
    {
        var resolved = await ReadNamesAsync([clientId], ct);
        return resolved.GetValueOrDefault(clientId) ?? string.Empty;
    }

    internal async Task<(string SenderName, string ClientName)> RequireNewMessageNamesAsync(
        Guid authorId,
        Guid clientId,
        bool requireClientAccount,
        string? existingClientName,
        CancellationToken ct)
    {
        var keepSnapshot = !string.IsNullOrEmpty(existingClientName);
        var ids = new List<Guid> { authorId };
        var needClient = requireClientAccount || (!keepSnapshot && clientId != authorId);
        if (needClient && clientId != authorId)
            ids.Add(clientId);

        var batch = await identity.GetUsersAsync(ids, ct);
        if (batch.Status != IdentityBatchStatus.Ok)
            throw new ServiceUnavailableException("Сервис профилей недоступен.");

        var author = batch.Find(authorId);
        if (author.Status != IdentityLookupStatus.Found)
            throw new ForbiddenException("Пользователь не найден.");

        if (requireClientAccount)
        {
            var client = batch.Find(clientId);
            if (client.Status != IdentityLookupStatus.Found || client.Role != AppRoles.Client)
                throw new NotFoundException("Клиент не найден.");
        }

        var senderName = ClientNameSnapshot.AuthorName(author);
        var clientName = keepSnapshot
            ? existingClientName!
            : clientId == authorId
                ? ClientNameSnapshot.FromIdentity(author)
                : ClientNameSnapshot.FromIdentity(batch.Find(clientId));

        return (senderName, clientName);
    }

    internal async Task EnsureBookingOwnedByClientAsync(Guid bookingId, Guid clientId, CancellationToken ct)
    {
        var link = await booking.GetBookingClientAsync(bookingId, ct);
        if (link.Status == BookingClientStatus.Unavailable)
            throw new ServiceUnavailableException("Сервис заявок недоступен.");

        if (link.Status != BookingClientStatus.Found || link.ClientId != clientId)
            throw new BadRequestException("Заявка не относится к клиенту этого чата.");
    }

    private async Task<Dictionary<Guid, Guid?>> SelectManagerIdsAsync(
        IReadOnlyList<Guid> clientIds,
        bool bookingRequired,
        CancellationToken ct)
    {
        if (clientIds.Count == 0)
            return [];

        IReadOnlyList<ClientBookingSnapshot> rows;
        try
        {
            rows = await RequireClientBookingsAsync(clientIds, ct);
        }
        catch (ServiceUnavailableException)
        {
            if (bookingRequired)
                throw;

            return clientIds.ToDictionary(id => id, _ => (Guid?)null);
        }

        var byClient = rows
            .GroupBy(item => item.ClientId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<ClientBookingSnapshot>)group.ToList());

        var selected = new Dictionary<Guid, Guid?>();
        foreach (var clientId in clientIds.Distinct())
        {
            byClient.TryGetValue(clientId, out var clientRows);
            selected[clientId] = ConversationHeaderSelector.SelectManagerId(clientRows ?? []);
        }

        return selected;
    }

    private async Task<Dictionary<Guid, string>> ManagerNamesAsync(IEnumerable<Guid> managerIds, CancellationToken ct) =>
        await ReadNamesAsync(managerIds.Distinct().ToList(), ct);

    private async Task<Dictionary<Guid, string>> ReadNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
            return [];

        var batch = await identity.GetUsersAsync(ids, ct);
        if (batch.Status != IdentityBatchStatus.Ok)
            return [];

        var names = new Dictionary<Guid, string>();
        foreach (var id in ids)
        {
            var name = ClientNameSnapshot.FromIdentity(batch.Find(id));
            if (name.Length > 0)
                names[id] = name;
        }

        return names;
    }
}
