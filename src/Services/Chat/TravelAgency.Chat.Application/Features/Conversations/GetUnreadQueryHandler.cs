using MediatR;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Chat.Application.Features.Conversations;

public sealed class GetUnreadQueryHandler(
    ICurrentUserService currentUser,
    IChatConversationRepository conversations,
    ConversationSupport support,
    ChatAccessGuard access)
    : IRequestHandler<GetUnreadQuery, object>
{
    public async Task<object> Handle(GetUnreadQuery query, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId == Guid.Empty)
            throw new ForbiddenException("Неизвестный пользователь.");

        if (ChatAccessPolicy.IsClient(currentUser.Role))
        {
            var own = await conversations.FindByClientIdAsync(userId, cancellationToken);
            if (own is null)
                return new DTOs.ClientUnreadDto(0);

            var count = await conversations.CountClientUnreadAsync(own.Id, own.ClientReadSeq, cancellationToken);
            return new DTOs.ClientUnreadDto(count);
        }

        if (!ChatAccessPolicy.CanManageConversations(currentUser.Role))
            throw new ForbiddenException("Счётчики недоступны.");

        var mineIds = await support.RequireManagerClientsAsync(userId, cancellationToken);
        var mine = mineIds.ToHashSet();
        var byClient = await conversations.CountStaffUnreadByClientAsync(cancellationToken);
        HashSet<Guid>? visibleOutside = null;
        if (ChatAccessPolicy.NeedsClientPicture(currentUser.Role, currentUser.Rights))
        {
            var outsideIds = byClient.Keys.Where(clientId => !mine.Contains(clientId)).ToList();
            visibleOutside = (await access.FreeClientIdsAsync(outsideIds, mineIds, cancellationToken)).ToHashSet();
        }

        var mineCount = 0;
        var outside = 0;
        foreach (var (clientId, count) in byClient)
        {
            if (mine.Contains(clientId))
                mineCount += count;
            else if (visibleOutside is null || visibleOutside.Contains(clientId))
                outside += count;
        }

        return new DTOs.StaffUnreadDto(mineCount, outside, mineCount + outside);
    }
}
