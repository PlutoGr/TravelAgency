using MediatR;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Chat.Application.Features.Conversations;

public sealed class GetConversationQueryHandler(
    ICurrentUserService currentUser,
    IChatConversationRepository conversations,
    ConversationSupport support)
    : IRequestHandler<GetConversationQuery, ConversationDetailsDto>
{
    public async Task<ConversationDetailsDto> Handle(GetConversationQuery query, CancellationToken cancellationToken)
    {
        var userId = RequireUser();
        var role = currentUser.Role;

        if (query.Lookup == ConversationLookup.Own)
        {
            if (!ChatAccessPolicy.IsClient(role))
                throw new ForbiddenException("Чат клиента доступен только клиенту.");

            var own = await conversations.FindByClientIdAsync(userId, cancellationToken);
            return await DescribeAsync(own, userId, role, userId, currentUser.DisplayName, cancellationToken);
        }

        if (query.Lookup == ConversationLookup.ByClient)
        {
            if (!ChatAccessPolicy.CanManageConversations(role))
                throw new ForbiddenException("Чат клиента доступен только сотрудникам.");

            var clientId = query.Id ?? Guid.Empty;
            var byClient = await conversations.FindByClientIdAsync(clientId, cancellationToken);
            return await DescribeAsync(byClient, userId, role, clientId, clientNameHint: null, cancellationToken);
        }

        var found = await conversations.FindByIdAsync(query.Id ?? Guid.Empty, cancellationToken);
        if (found is null)
        {
            if (ChatAccessPolicy.CanManageConversations(role))
                throw new NotFoundException("Чат не найден.");

            throw new ForbiddenException("Нет доступа к этому чату.");
        }

        if (!ChatAccessPolicy.CanRead(role, userId, found.ClientId))
            throw new ForbiddenException("Нет доступа к этому чату.");

        return await DescribeAsync(found, userId, role, found.ClientId, clientNameHint: null, cancellationToken);
    }

    private async Task<ConversationDetailsDto> DescribeAsync(
        ChatConversation? conversation,
        Guid userId,
        string? role,
        Guid clientId,
        string? clientNameHint,
        CancellationToken ct)
    {
        var picture = await support.PictureAsync(clientId, ct);
        if (conversation is null)
        {
            var hinted = ClientNameSnapshot.FromSender(clientNameHint);
            if (hinted.Length == 0 && ChatAccessPolicy.CanManageConversations(role))
                hinted = await support.NameForStaffMessageAsync(clientId, ct);

            return new ConversationDetailsDto(
                null,
                clientId,
                hinted,
                false,
                picture.Header,
                picture.Bookings,
                0,
                0,
                null,
                0);
        }

        var names = await support.OverlayNamesAsync([conversation], ct);
        var unread = ChatAccessPolicy.IsClient(role)
            ? await conversations.CountClientUnreadAsync(conversation.Id, conversation.ClientReadSeq, ct)
            : (await conversations.CountStaffUnreadByConversationAsync([conversation.Id], ct))
                .GetValueOrDefault(conversation.Id);

        return new ConversationDetailsDto(
            conversation.Id,
            conversation.ClientId,
            names.GetValueOrDefault(conversation.Id) ?? conversation.ClientName,
            true,
            picture.Header,
            picture.Bookings,
            conversation.ClientReadSeq,
            conversation.AgencyReadSeq,
            ChatAccessPolicy.IsClient(role) ? null : conversation.AgencyReadBy,
            unread);
    }

    private Guid RequireUser()
    {
        if (currentUser.UserId == Guid.Empty)
            throw new ForbiddenException("Неизвестный пользователь.");

        return currentUser.UserId;
    }
}
