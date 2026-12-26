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
/// Отправка через REST. Имена берутся из Identity. После сохранения рассылает живые события;
/// сбой рассылки ответ не меняет. Повтор уже сохранённого сообщения Identity не вызывает.
/// </summary>
public sealed class SendConversationMessageCommandHandler(
    ICurrentUserService currentUser,
    IChatMessageRepository messages,
    IChatConversationRepository conversations,
    ConversationSupport support,
    IChatEventPublisher events,
    IMediaGrpcClient media,
    ChatAccessGuard access,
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
        var target = await ResolveTargetAsync(command, userId, role, cancellationToken);

        var clientMessageId = ChatMessage.NormalizeOptional(
            command.ClientMessageId,
            ChatMessage.MaxClientMessageIdLength,
            nameof(ChatMessage.ClientMessageId));
        if (clientMessageId is not null)
        {
            var stored = await messages.FindByClientMessageAsync(
                target.ClientId,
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
                    target.ClientId,
                    storedDto,
                    cancellationToken);
                return storedDto;
            }
        }

        if (command.BookingId is Guid bookingId)
            await support.EnsureBookingOwnedByClientAsync(bookingId, target.ClientId, cancellationToken);

        var (attachments, scans) = await ConversationAttachments.RequireForSendAsync(
            media,
            command.AttachmentIds,
            userId,
            target.ClientId,
            cancellationToken);

        if (attachments is { Count: > 0 })
        {
            var bound = await media.BindChatAttachmentsAsync(
                attachments.Select(attachment => attachment.MediaId).ToArray(),
                cancellationToken);
            if (bound.Count != attachments.Count || attachments.Any(attachment => !bound.Contains(attachment.MediaId)))
                throw new BadRequestException("Вложение нельзя отправить.");
        }

        var (senderName, clientName) = await support.RequireNewMessageNamesAsync(
            userId,
            target.ClientId,
            target.RequireClientAccount,
            target.ExistingClientName,
            cancellationToken);

        var created = await messages.AppendAsync(
            new AppendChatMessage(
                target.ClientId,
                clientName,
                userId.ToString(),
                senderName,
                MapRole(role),
                command.Text ?? string.Empty,
                command.BookingId,
                command.ClientMessageId,
                attachments),
            cancellationToken);

        var dto = created.ToConversationDto(scans);
        await ChatEventDispatch.AfterMessageAsync(
            events,
            logger,
            conversationCreated: !target.ConversationExists,
            created.ConversationId,
            target.ClientId,
            dto,
            cancellationToken);
        return dto;
    }

    private async Task<SendTarget> ResolveTargetAsync(
        SendConversationMessageCommand command,
        Guid userId,
        string? role,
        CancellationToken ct)
    {
        if (command.Target == ConversationSendTarget.Own)
        {
            if (!ChatAccessPolicy.IsClient(role))
                throw new ForbiddenException("Писать от своего имени может только клиент.");

            var own = await conversations.FindByClientIdAsync(userId, ct);
            return SendTarget.From(userId, own, requireClientAccount: false);
        }

        if (command.Target == ConversationSendTarget.ByClient)
        {
            if (!ChatAccessPolicy.CanManageConversations(role))
                throw new ForbiddenException("Писать клиенту может только сотрудник.");

            var clientId = command.ClientId ?? Guid.Empty;
            await access.EnsureCanWriteAsync(role, userId, currentUser.Rights, clientId, ct);
            var existing = await conversations.FindByClientIdAsync(clientId, ct);
            return SendTarget.From(clientId, existing, requireClientAccount: existing is null);
        }

        var conversation = await conversations.FindByIdAsync(command.ConversationId ?? Guid.Empty, ct);
        if (conversation is null)
        {
            if (ChatAccessPolicy.CanManageConversations(role))
                throw new NotFoundException("Чат не найден.");

            throw new ForbiddenException("Нет доступа к этому чату.");
        }

        await access.EnsureCanWriteAsync(role, userId, currentUser.Rights, conversation.ClientId, ct);

        return SendTarget.From(conversation.ClientId, conversation, requireClientAccount: false);
    }

    private static SenderRole MapRole(string? role) => role switch
    {
        AppRoles.Client => SenderRole.Client,
        AppRoles.Manager => SenderRole.Manager,
        AppRoles.Admin => SenderRole.Admin,
        _ => throw new ForbiddenException("Неизвестная роль.")
    };

    private sealed record SendTarget(
        Guid ClientId,
        bool RequireClientAccount,
        string? ExistingClientName,
        bool ConversationExists)
    {
        public static SendTarget From(Guid clientId, ChatConversation? conversation, bool requireClientAccount) =>
            new(
                clientId,
                requireClientAccount,
                conversation is not null && !string.IsNullOrEmpty(conversation.ClientName)
                    ? conversation.ClientName
                    : null,
                conversation is not null);
    }
}
