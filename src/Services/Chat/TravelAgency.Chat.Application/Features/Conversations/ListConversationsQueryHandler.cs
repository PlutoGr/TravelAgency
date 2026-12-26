using MediatR;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Chat.Application.Features.Conversations;

public sealed class ListConversationsQueryHandler(
    ICurrentUserService currentUser,
    IChatConversationRepository conversations,
    ConversationSupport support,
    ChatAccessGuard access)
    : IRequestHandler<ListConversationsQuery, ConversationListDto>
{
    public async Task<ConversationListDto> Handle(ListConversationsQuery query, CancellationToken cancellationToken)
    {
        var userId = RequireUser();
        if (!ChatAccessPolicy.CanManageConversations(currentUser.Role))
            throw new ForbiddenException("Список чатов доступен только сотрудникам.");

        if (!ConversationCursorCodec.TryDecode(query.Cursor, out var cursorAt, out var cursorId))
            throw new BadRequestException("Курсор списка не распознан.");

        var hasCursor = !string.IsNullOrWhiteSpace(query.Cursor);
        IReadOnlyCollection<Guid>? clientIds = null;
        if (query.Tab == "mine")
        {
            clientIds = await support.RequireManagerClientsAsync(userId, cancellationToken);
        }
        else if (ChatAccessPolicy.NeedsClientPicture(currentUser.Role, currentUser.Rights))
        {
            var mine = await support.RequireManagerClientsAsync(userId, cancellationToken);
            var all = await conversations.ListClientIdsAsync(cancellationToken);
            clientIds = await access.FreeClientIdsAsync(all, mine, cancellationToken);
        }

        var limit = PageLimit.Clamp(query.Limit);
        var pattern = ChatSearchPattern.Prepare(query.Query).Parameter;
        var page = await conversations.ListAsync(
            clientIds,
            limit,
            hasCursor ? cursorAt : null,
            hasCursor ? cursorId : null,
            cancellationToken,
            pattern);

        var pageNames = await support.DescribePageAsync(
            page.Items,
            bookingRequired: query.Tab == "mine",
            cancellationToken);
        var ids = page.Items.Select(item => item.Id).ToList();
        var texts = await conversations.LastMessageTextsAsync(ids, cancellationToken);
        var unread = await conversations.CountStaffUnreadByConversationAsync(ids, cancellationToken);

        var items = page.Items.Select(item =>
        {
            var label = pageNames.Labels.GetValueOrDefault(item.ClientId) ?? ManagerLabel.Empty;
            return new ConversationListItemDto(
                item.Id,
                item.ClientId,
                pageNames.ClientNames.GetValueOrDefault(item.Id) ?? item.ClientName,
                texts.TryGetValue(item.Id, out var text) ? MessagePreview.From(text) : string.Empty,
                item.LastMessageAt,
                unread.GetValueOrDefault(item.Id),
                label.ManagerId,
                label.ManagerName);
        }).ToList();

        var last = page.Items.Count > 0 ? page.Items[^1] : null;
        var next = last is null
            ? null
            : ConversationCursorCodec.Encode(last.LastMessageAt, last.Id, page.HasMore);

        return new ConversationListDto(items, next);
    }

    private Guid RequireUser()
    {
        if (currentUser.UserId == Guid.Empty)
            throw new ForbiddenException("Неизвестный пользователь.");

        return currentUser.UserId;
    }
}
