using MediatR;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Chat.Application.Features.Conversations;

public sealed class MarkConversationReadCommandHandler(
    ICurrentUserService currentUser,
    IChatConversationRepository conversations)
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

        if (!ChatAccessPolicy.CanWrite(currentUser.Role, userId, conversation.ClientId))
            throw new ForbiddenException("Нет доступа к этому чату.");

        var side = ChatAccessPolicy.IsClient(currentUser.Role)
            ? ConversationReadSide.Client
            : ConversationReadSide.Agency;

        var updated = await conversations.AdvanceReadAsync(
            conversation.Id,
            side,
            command.UpToSeq!.Value,
            userId,
            cancellationToken);

        var current = updated ?? conversation;
        return new ReadStateDto(
            current.ClientReadSeq,
            current.AgencyReadSeq,
            ChatAccessPolicy.IsClient(currentUser.Role) ? null : current.AgencyReadBy);
    }
}
