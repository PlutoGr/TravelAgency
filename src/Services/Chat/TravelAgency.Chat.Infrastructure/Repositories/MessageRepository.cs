using Microsoft.EntityFrameworkCore;
using Npgsql;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Chat.Infrastructure.Persistence;

namespace TravelAgency.Chat.Infrastructure.Repositories;

public class MessageRepository : IChatMessageRepository
{
    private readonly ChatDbContext _db;
    private readonly TimeProvider _clock;

    public MessageRepository(ChatDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<IReadOnlyList<ChatMessage>> GetByBookingIdAsync(Guid bookingId, CancellationToken ct = default)
    {
        return await _db.Messages
            .Where(m => m.BookingId == bookingId)
            .OrderBy(m => m.Seq)
            .ToListAsync(ct);
    }

    public async Task<ChatMessage?> FindByClientMessageAsync(
        Guid clientId,
        string senderId,
        string clientMessageId,
        CancellationToken ct = default)
    {
        return await (
            from message in _db.Messages.AsNoTracking()
            join conversation in _db.Conversations.AsNoTracking()
                on message.ConversationId equals conversation.Id
            where conversation.ClientId == clientId
                  && message.SenderId == senderId
                  && message.ClientMessageId == clientMessageId
            select message
        ).FirstOrDefaultAsync(ct);
    }

    public async Task<ChatMessage> AppendAsync(AppendChatMessage message, CancellationToken ct = default)
    {
        var normalized = message with
        {
            ClientMessageId = ChatMessage.NormalizeOptional(
                message.ClientMessageId,
                ChatMessage.MaxClientMessageIdLength,
                nameof(ChatMessage.ClientMessageId)),
            EventKey = ChatMessage.NormalizeOptional(
                message.EventKey,
                ChatMessage.MaxEventKeyLength,
                nameof(ChatMessage.EventKey)),
            ExternalMessageId = ChatMessage.NormalizeOptional(
                message.ExternalMessageId,
                ChatMessage.MaxExternalMessageIdLength,
                nameof(ChatMessage.ExternalMessageId))
        };

        try
        {
            return await AppendCoreAsync(normalized, ct);
        }
        catch (DbUpdateException ex) when (IsConversationClientConflict(ex))
        {
            _db.ChangeTracker.Clear();
            return await AppendCoreAsync(normalized, ct);
        }
    }

    private async Task<ChatMessage> AppendCoreAsync(AppendChatMessage draft, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var conversation = await LockConversationAsync(draft, ct);

        if (draft.ClientMessageId is not null)
        {
            var existing = await _db.Messages.FirstOrDefaultAsync(
                m => m.ConversationId == conversation.Id
                     && m.SenderId == draft.SenderId
                     && m.ClientMessageId == draft.ClientMessageId,
                ct);
            if (existing is not null)
            {
                if (_db.ChangeTracker.HasChanges())
                    await _db.SaveChangesAsync(ct);

                await tx.CommitAsync(ct);
                return existing;
            }
        }

        var seq = conversation.NextSeq();
        var message = ChatMessage.Create(
            conversation.Id,
            seq,
            draft.SenderId,
            draft.SenderName,
            draft.SenderRole,
            draft.Text,
            _clock,
            draft.BookingId,
            draft.ClientMessageId,
            draft.Attachments,
            draft.Kind,
            draft.EventKey,
            draft.Channel,
            draft.ExternalMessageId);
        conversation.NoteMessage(message.CreatedAt);

        _db.Messages.Add(message);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return message;
    }

    private async Task<ChatConversation> LockConversationAsync(AppendChatMessage draft, CancellationToken ct)
    {
        var conversation = await _db.Conversations
            .SingleOrDefaultAsync(c => c.ClientId == draft.ClientId, ct);

        if (conversation is null)
        {
            conversation = ChatConversation.Start(draft.ClientId, draft.ClientName);
            _db.Conversations.Add(conversation);
            await _db.SaveChangesAsync(ct);
        }

        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM chat_conversations WHERE id = {conversation.Id} FOR UPDATE",
            ct);
        await _db.Entry(conversation).ReloadAsync(ct);
        conversation.RememberClientName(draft.ClientName);
        return conversation;
    }

    private static bool IsConversationClientConflict(DbUpdateException exception)
    {
        if (exception.InnerException is not PostgresException postgres)
            return false;

        return postgres.SqlState == PostgresErrorCodes.UniqueViolation
               && postgres.ConstraintName == "ux_chat_conversations_client_id";
    }
}
