using MediatR;
using Microsoft.Extensions.Logging;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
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
    IIdentityGrpcClient identity,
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
        var senderName = currentUser.DisplayName;
        var senderRole = MapRoleToSenderRole(role);
        var clientName = await ClientNameAsync(userId, bookingClientId, senderName, cancellationToken);

        var conversationExisted = await conversations.FindByClientIdAsync(bookingClientId, cancellationToken) is not null;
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

    private async Task<string> ClientNameAsync(
        Guid userId,
        Guid bookingClientId,
        string senderName,
        CancellationToken cancellationToken)
    {
        if (userId == bookingClientId)
            return ClientNameSnapshot.FromSender(senderName);

        var existing = await conversations.FindByClientIdAsync(bookingClientId, cancellationToken);
        if (existing is not null && existing.ClientName.Length > 0)
            return existing.ClientName;

        var lookup = await identity.GetUserAsync(bookingClientId, cancellationToken);
        return ClientNameSnapshot.FromIdentity(lookup);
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
