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
        var stored = await AppendTrackedAsync(message, ct);
        return stored.Message;
    }

    public async Task<IReadOnlySet<Guid>> ListReferencedMediaIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct = default)
    {
        var wanted = ids.Where(id => id != Guid.Empty).ToHashSet();
        if (wanted.Count == 0)
            return new HashSet<Guid>();

        var texts = wanted.Select(id => id.ToString("D")).ToArray();
        var rows = await _db.Database
            .SqlQuery<string>($"""
                SELECT DISTINCT attachment->>'mediaId' AS "Value"
                FROM chat_messages
                CROSS JOIN LATERAL jsonb_array_elements(attachments) AS attachment
                WHERE attachments IS NOT NULL
                  AND jsonb_typeof(attachments) = 'array'
                  AND attachment->>'mediaId' = ANY({texts})
                """)
            .ToListAsync(ct);

        var found = new HashSet<Guid>();
        foreach (var row in rows)
        {
            if (Guid.TryParse(row, out var id) && wanted.Contains(id))
                found.Add(id);
        }

        return found;
    }

    public async Task<AppendedChatMessage> AppendTrackedAsync(AppendChatMessage message, CancellationToken ct = default)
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
        catch (DbUpdateException ex) when (IsEventKeyConflict(ex) && normalized.EventKey is not null)
        {
            _db.ChangeTracker.Clear();
            var existing = await _db.Messages.AsNoTracking()
                .FirstOrDefaultAsync(m => m.EventKey == normalized.EventKey, ct);
            if (existing is null)
                throw;

            return new AppendedChatMessage(existing, false);
        }
    }

    private async Task<AppendedChatMessage> AppendCoreAsync(AppendChatMessage draft, CancellationToken ct)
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
                return new AppendedChatMessage(existing, false);
            }
        }

        if (draft.EventKey is not null)
        {
            var existing = await _db.Messages.FirstOrDefaultAsync(m => m.EventKey == draft.EventKey, ct);
            if (existing is not null)
            {
                if (_db.ChangeTracker.HasChanges())
                    await _db.SaveChangesAsync(ct);

                await tx.CommitAsync(ct);
                return new AppendedChatMessage(existing, false);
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
            draft.ExternalMessageId,
            draft.OccurredAt,
            draft.EventType,
            draft.EventDataJson);
        conversation.NoteMessage(message.CreatedAt);

        _db.Messages.Add(message);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new AppendedChatMessage(message, true);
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

    private static bool IsEventKeyConflict(DbUpdateException exception)
    {
        if (exception.InnerException is not PostgresException postgres)
            return false;

        return postgres.SqlState == PostgresErrorCodes.UniqueViolation
               && postgres.ConstraintName == "ux_chat_messages_event_key";
    }
}
