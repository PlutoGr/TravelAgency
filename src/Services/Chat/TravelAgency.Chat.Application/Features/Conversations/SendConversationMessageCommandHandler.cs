using MediatR;
using Microsoft.Extensions.Logging;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Application.Mapping;
using TravelAgency.Chat.Application.Realtime;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.Application.Features.Conversations;

/// <summary>
/// Отправка через REST. После сохранения рассылает живые события; сбой рассылки ответ не меняет.
/// </summary>
public sealed class SendConversationMessageCommandHandler(
    ICurrentUserService currentUser,
    IChatMessageRepository messages,
    IChatConversationRepository conversations,
    ConversationSupport support,
    IChatEventPublisher events,
    ILogger<SendConversationMessageCommandHandler> logger)
    : IRequestHandler<SendConversationMessageCommand, ConversationMessageDto>
{
    public async Task<ConversationMessageDto> Handle(
        SendConversationMessageCommand command,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId == Guid.Empty)
            throw new ForbiddenException("Неизвестный пользователь.");

        var role = currentUser.Role;
        var (clientId, clientName) = await ResolveTargetAsync(command, userId, role, cancellationToken);

        var clientMessageId = ChatMessage.NormalizeOptional(
            command.ClientMessageId,
            ChatMessage.MaxClientMessageIdLength,
            nameof(ChatMessage.ClientMessageId));
        if (clientMessageId is not null)
        {
            var stored = await messages.FindByClientMessageAsync(
                clientId,
                userId.ToString(),
                clientMessageId,
                cancellationToken);
            if (stored is not null)
            {
                var storedDto = stored.ToConversationDto();
                await ChatEventDispatch.AfterMessageAsync(
                    events,
                    logger,
                    conversationCreated: stored.Seq == 1,
                    stored.ConversationId,
                    clientId,
                    storedDto,
                    cancellationToken);
                return storedDto;
            }
        }

        if (command.BookingId is Guid bookingId)
            await support.EnsureBookingOwnedByClientAsync(bookingId, clientId, cancellationToken);

        var conversationExisted = await conversations.FindByClientIdAsync(clientId, cancellationToken) is not null;
        var created = await messages.AppendAsync(
            new AppendChatMessage(
                clientId,
                clientName,
                userId.ToString(),
                currentUser.DisplayName,
                MapRole(role),
                command.Text ?? string.Empty,
                command.BookingId,
                command.ClientMessageId),
            cancellationToken);

        var dto = created.ToConversationDto();
        await ChatEventDispatch.AfterMessageAsync(
            events,
            logger,
            conversationCreated: !conversationExisted,
            created.ConversationId,
            clientId,
            dto,
            cancellationToken);
        return dto;
    }

    private async Task<(Guid ClientId, string ClientName)> ResolveTargetAsync(
        SendConversationMessageCommand command,
        Guid userId,
        string? role,
        CancellationToken ct)
    {
        if (command.Target == ConversationSendTarget.Own)
        {
            if (!ChatAccessPolicy.IsClient(role))
                throw new ForbiddenException("Писать от своего имени может только клиент.");

            return (userId, ClientNameSnapshot.FromSender(currentUser.DisplayName));
        }

        if (command.Target == ConversationSendTarget.ByClient)
        {
            if (!ChatAccessPolicy.CanManageConversations(role))
                throw new ForbiddenException("Писать клиенту может только сотрудник.");

            var clientId = command.ClientId ?? Guid.Empty;
            var existing = await conversations.FindByClientIdAsync(clientId, ct);
            if (existing is null)
                await support.EnsureClientAccountAsync(clientId, ct);

            var name = await support.NameForStaffMessageAsync(clientId, ct);
            return (clientId, name);
        }

        var conversation = await conversations.FindByIdAsync(command.ConversationId ?? Guid.Empty, ct);
        if (conversation is null)
        {
            if (ChatAccessPolicy.CanManageConversations(role))
                throw new NotFoundException("Чат не найден.");

            throw new ForbiddenException("Нет доступа к этому чату.");
        }

        if (!ChatAccessPolicy.CanWrite(role, userId, conversation.ClientId))
            throw new ForbiddenException("Нет доступа к этому чату.");

        var clientName = userId == conversation.ClientId
            ? ClientNameSnapshot.FromSender(currentUser.DisplayName)
            : await support.NameForStaffMessageAsync(conversation.ClientId, ct);

        return (conversation.ClientId, clientName);
    }

    private static SenderRole MapRole(string? role) => role switch
    {
        AppRoles.Client => SenderRole.Client,
        AppRoles.Manager => SenderRole.Manager,
        AppRoles.Admin => SenderRole.Admin,
        _ => throw new ForbiddenException("Неизвестная роль.")
    };
}
