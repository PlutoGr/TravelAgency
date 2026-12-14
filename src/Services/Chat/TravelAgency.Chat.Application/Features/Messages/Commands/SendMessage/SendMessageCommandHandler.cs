using MediatR;
using Microsoft.Extensions.Logging;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Application.Mapping;
using TravelAgency.Chat.Application.Realtime;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Chat.Domain.ValueObjects;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.Application.Features.Messages.Commands.SendMessage;

/// <summary>
/// Handles SendMessageCommand: verifies booking access, creates and persists a chat message.
/// </summary>
public sealed class SendMessageCommandHandler(
    IBookingGrpcClient bookingGrpcClient,
    ICurrentUserService currentUser,
    IChatMessageRepository messageRepository,
    IChatConversationRepository conversations,
    ConversationSupport support,
    IChatEventPublisher events,
    ILogger<SendMessageCommandHandler> logger)
    : IRequestHandler<SendMessageCommand, ChatMessageDto>
{
    public async Task<ChatMessageDto> Handle(SendMessageCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        var canAccess = await bookingGrpcClient.ValidateBookingAccessAsync(command.BookingId, userId, cancellationToken);
        if (!canAccess)
            throw new ForbiddenException("You do not have access to this booking.");

        var canWrite = await bookingGrpcClient.CanWriteBookingAsync(command.BookingId, userId, cancellationToken);
        if (!canWrite)
            throw new ForbiddenException("You do not have permission to write in this booking.");

        if (userId == Guid.Empty)
            throw new ForbiddenException("Invalid user identity.");

        var clientId = await bookingGrpcClient.GetBookingClientIdAsync(command.BookingId, cancellationToken);
        if (clientId is not Guid bookingClientId || bookingClientId == Guid.Empty)
            throw new ForbiddenException("You do not have access to this booking.");

        var role = currentUser.Role;
        var senderRole = MapRoleToSenderRole(role);
        var existing = await conversations.FindByClientIdAsync(bookingClientId, cancellationToken);
        var (senderName, clientName) = await support.RequireNewMessageNamesAsync(
            userId,
            bookingClientId,
            requireClientAccount: false,
            existing is not null && existing.ClientName.Length > 0 ? existing.ClientName : null,
            cancellationToken);

        var conversationExisted = existing is not null;
        var created = await messageRepository.AppendAsync(
            new AppendChatMessage(
                bookingClientId,
                clientName,
                userId.ToString(),
                senderName,
                senderRole,
                command.Text ?? string.Empty,
                command.BookingId,
                Attachments: ChatAttachment.FromLegacyMediaIds(command.Attachments)),
            cancellationToken);
        await ChatEventDispatch.AfterMessageAsync(
            events,
            logger,
            conversationCreated: !conversationExisted,
            created.ConversationId,
            bookingClientId,
            created.ToConversationDto(),
            cancellationToken);
        return created.ToDto();
    }

    private static SenderRole MapRoleToSenderRole(string role)
    {
        return role switch
        {
            AppRoles.Client => SenderRole.Client,
            AppRoles.Manager => SenderRole.Manager,
            AppRoles.Admin => SenderRole.Admin,
            _ => SenderRole.Client
        };
    }
}
