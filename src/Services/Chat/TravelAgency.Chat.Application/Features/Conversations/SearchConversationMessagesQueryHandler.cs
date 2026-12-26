using MediatR;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Chat.Application.Features.Conversations;

public sealed class SearchConversationMessagesQueryHandler(
    ICurrentUserService currentUser,
    IChatConversationRepository conversations,
    IMediaGrpcClient media,
    ChatAccessGuard access)
    : IRequestHandler<SearchConversationMessagesQuery, ConversationSearchDto>
{
    public async Task<ConversationSearchDto> Handle(
        SearchConversationMessagesQuery query,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId == Guid.Empty)
            throw new ForbiddenException("Неизвестный пользователь.");

        if (!ChatSearchPattern.IsAcceptableConversationQuery(query.Query))
            throw new BadRequestException("Параметр q обязателен и не длиннее 100 символов.");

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

        var prepared = ChatSearchPattern.Prepare(query.Query);
        var needle = ChatSearchPattern.Trim(query.Query)!;
        var matches = await conversations.SearchHumanMessagesAsync(
            conversation.Id,
            prepared.Parameter!,
            query.BookingId,
            query.WithoutBooking,
            cancellationToken);

        var scans = await ConversationAttachments.ReadScanStatusesAsync(
            media,
            matches.SelectMany(message => message.Attachments ?? []).Select(attachment => attachment.MediaId),
            cancellationToken);

        var seqs = new List<long>();
        foreach (var message in matches.OrderBy(message => message.Seq))
        {
            if (ChatSearchMatch.Counts(message, needle, scans))
                seqs.Add(message.Seq);
        }

        var total = seqs.Count;
        if (total > ChatSearchPattern.MaxHits)
            seqs = seqs.GetRange(total - ChatSearchPattern.MaxHits, ChatSearchPattern.MaxHits);

        return new ConversationSearchDto(seqs, total);
    }
}
