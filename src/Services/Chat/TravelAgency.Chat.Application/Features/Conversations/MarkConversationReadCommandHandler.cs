using MediatR;
using Microsoft.Extensions.Logging;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Application.Realtime;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Chat.Application.Features.Conversations;

public sealed class MarkConversationReadCommandHandler(
    ICurrentUserService currentUser,
    IChatConversationRepository conversations,
    IChatEventPublisher events,
    ChatAccessGuard access,
    ILogger<MarkConversationReadCommandHandler> logger)
    : IRequestHandler<MarkConversationReadCommand, ReadStateDto>
{
    public async Task<ReadStateDto> Handle(MarkConversationReadCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId == Guid.Empty)
            throw new ForbiddenException("Неизвестный пользователь.");

        var conversation = await conversations.FindByIdAsync(command.ConversationId, cancellationToken);
        if (conversation is null)
        {
            if (ChatAccessPolicy.CanManageConversations(currentUser.Role))
                throw new NotFoundException("Чат не найден.");

            throw new ForbiddenException("Нет доступа к этому чату.");
        }

        await access.EnsureCanWriteAsync(
            currentUser.Role,
            userId,
            currentUser.Rights,
            conversation.ClientId,
            cancellationToken);

        var side = ChatAccessPolicy.IsClient(currentUser.Role)
            ? ConversationReadSide.Client
            : ConversationReadSide.Agency;
        var before = side == ConversationReadSide.Agency ? conversation.AgencyReadSeq : conversation.ClientReadSeq;

        var updated = await conversations.AdvanceReadAsync(
            conversation.Id,
            side,
            command.UpToSeq!.Value,
            userId,
            cancellationToken);

        var current = updated ?? conversation;
        var after = side == ConversationReadSide.Agency ? current.AgencyReadSeq : current.ClientReadSeq;
        if (after > before)
        {
            var sideName = side == ConversationReadSide.Agency ? "agency" : "client";
            await ChatEventDispatch.ReadUpToAsync(
                events,
                logger,
                current.Id,
                current.ClientId,
                sideName,
                after,
                cancellationToken);
        }

        return new ReadStateDto(
            current.ClientReadSeq,
            current.AgencyReadSeq,
            ChatAccessPolicy.IsClient(currentUser.Role) ? null : current.AgencyReadBy);
    }
}
