using MediatR;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Application.Mapping;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Chat.Application.Features.Conversations;

public sealed class GetConversationMessagesQueryHandler(
    ICurrentUserService currentUser,
    IChatConversationRepository conversations,
    IMediaGrpcClient media,
    ChatAccessGuard access)
    : IRequestHandler<GetConversationMessagesQuery, MessagePageDto>
{
    public async Task<MessagePageDto> Handle(GetConversationMessagesQuery query, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId == Guid.Empty)
            throw new ForbiddenException("Неизвестный пользователь.");

        var conversation = await conversations.FindByIdAsync(query.ConversationId, cancellationToken);
        if (conversation is null)
        {
            if (ChatAccessPolicy.CanManageConversations(currentUser.Role))
                throw new NotFoundException("Чат не найден.");

            throw new ForbiddenException("Нет доступа к этому чату.");
        }

        await access.EnsureCanReadAsync(
            currentUser.Role,
            userId,
            currentUser.Rights,
            conversation.ClientId,
            cancellationToken);

        var page = await conversations.ListMessagesAsync(
            conversation.Id,
            new MessageWindow(
                query.BeforeSeq,
                query.AfterSeq,
                query.AroundSeq,
                PageLimit.Clamp(query.Limit),
                query.BookingId,
                query.WithoutBooking),
            cancellationToken);

        var scans = await ConversationAttachments.ReadScanStatusesAsync(
            media,
            page.Items.SelectMany(message => message.Attachments ?? []).Select(attachment => attachment.MediaId),
            cancellationToken);

        return new MessagePageDto(
            page.Items.Select(message => message.ToConversationDto(scans)).ToList(),
            page.HasMoreBefore,
            page.HasMoreAfter);
    }
}
