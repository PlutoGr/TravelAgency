using Microsoft.EntityFrameworkCore;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;
using TravelAgency.Chat.Infrastructure.Persistence;
using TravelAgency.Chat.Infrastructure.Persistence.Configurations;

namespace TravelAgency.Chat.Infrastructure.Repositories;

public sealed class ConversationRepository : IChatConversationRepository
{
    private readonly ChatDbContext _db;
    private readonly TimeProvider _clock;

    public ConversationRepository(ChatDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public Task<ChatConversation?> FindByIdAsync(Guid id, CancellationToken ct = default) =>
        _db.Conversations.AsNoTracking().SingleOrDefaultAsync(conversation => conversation.Id == id, ct);

    public Task<ChatConversation?> FindByClientIdAsync(Guid clientId, CancellationToken ct = default) =>
        _db.Conversations.AsNoTracking().SingleOrDefaultAsync(conversation => conversation.ClientId == clientId, ct);

    public async Task<IReadOnlyList<Guid>> ListClientIdsAsync(CancellationToken ct = default) =>
        await _db.Conversations.AsNoTracking().Select(conversation => conversation.ClientId).ToListAsync(ct);

    public async Task<ConversationListPage> ListAsync(
        IReadOnlyCollection<Guid>? clientIds,
        int limit,
        DateTime? cursorLastMessageAtUtc,
        Guid? cursorId,
        CancellationToken ct = default,
        string? ilikePattern = null)
    {
        if (clientIds is not null && clientIds.Count == 0)
            return new ConversationListPage([], false);

        var query = _db.Conversations.AsNoTracking();
        if (clientIds is not null)
            query = query.Where(conversation => clientIds.Contains(conversation.ClientId));

        if (ilikePattern is not null)
        {
            var pattern = ilikePattern;
            var escape = ChatSearchPattern.EscapeCharacter;
            query = query.Where(conversation =>
                EF.Functions.ILike(conversation.ClientName, pattern, escape)
                || _db.Messages.Any(message =>
                    message.ConversationId == conversation.Id
                    && message.Kind == MessageKind.Human
                    && EF.Functions.ILike(message.Text, pattern, escape)));
        }

        if (cursorLastMessageAtUtc is DateTime at && cursorId is Guid id)
        {
            query = query.Where(conversation =>
                conversation.LastMessageAt < at
                || (conversation.LastMessageAt == at && conversation.Id.CompareTo(id) < 0));
        }

        var rows = await query
            .OrderByDescending(conversation => conversation.LastMessageAt)
            .ThenByDescending(conversation => conversation.Id)
            .Take(limit + 1)
            .ToListAsync(ct);

        var hasMore = rows.Count > limit;
        if (hasMore)
            rows.RemoveAt(rows.Count - 1);

        return new ConversationListPage(rows, hasMore);
    }

    public async Task<IReadOnlyList<ChatMessage>> SearchHumanMessagesAsync(
        Guid conversationId,
        string ilikePattern,
        Guid? bookingId,
        bool withoutBooking,
        CancellationToken ct = default)
    {
        var pattern = ilikePattern;
        var escape = ChatSearchPattern.EscapeCharacter;
        var query = _db.Messages.AsNoTracking().Where(message =>
            message.ConversationId == conversationId
            && message.Kind == MessageKind.Human
            && EF.Functions.ILike(
                EF.Property<string>(message, MessageEntityConfiguration.SearchDocumentProperty),
                pattern,
                escape));

        if (bookingId is Guid id)
            query = query.Where(message => message.BookingId == id);
        else if (withoutBooking)
            query = query.Where(message => message.BookingId == null);

        return await query.OrderBy(message => message.Seq).ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> LastMessageTextsAsync(
        IReadOnlyCollection<Guid> conversationIds,
        CancellationToken ct = default)
    {
        if (conversationIds.Count == 0)
            return new Dictionary<Guid, string>();

        var rows = await (
            from message in _db.Messages.AsNoTracking()
            join conversation in _db.Conversations.AsNoTracking()
                on message.ConversationId equals conversation.Id
            where conversationIds.Contains(message.ConversationId) && message.Seq == conversation.LastSeq
            select new { message.ConversationId, message.Text }
        ).ToListAsync(ct);

        return rows
            .GroupBy(row => row.ConversationId)
            .ToDictionary(group => group.Key, group => group.First().Text);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountStaffUnreadByConversationAsync(
        IReadOnlyCollection<Guid> conversationIds,
        CancellationToken ct = default)
    {
        if (conversationIds.Count == 0)
            return new Dictionary<Guid, int>();

        var rows = await (
            from message in _db.Messages.AsNoTracking()
            join conversation in _db.Conversations.AsNoTracking()
                on message.ConversationId equals conversation.Id
            where conversationIds.Contains(conversation.Id)
                  && message.Kind == MessageKind.Human
                  && message.SenderRole == SenderRole.Client
                  && message.Seq > conversation.AgencyReadSeq
            group message by message.ConversationId
            into grouped
            select new { Id = grouped.Key, Count = grouped.Count() }
        ).ToListAsync(ct);

        return rows.ToDictionary(row => row.Id, row => row.Count);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountStaffUnreadByClientAsync(CancellationToken ct = default)
    {
        var rows = await (
            from message in _db.Messages.AsNoTracking()
            join conversation in _db.Conversations.AsNoTracking()
                on message.ConversationId equals conversation.Id
            where message.Kind == MessageKind.Human
                  && message.SenderRole == SenderRole.Client
                  && message.Seq > conversation.AgencyReadSeq
            group message by conversation.ClientId
            into grouped
            select new { ClientId = grouped.Key, Count = grouped.Count() }
        ).ToListAsync(ct);

        return rows.ToDictionary(row => row.ClientId, row => row.Count);
    }

    public Task<int> CountClientUnreadAsync(Guid conversationId, long clientReadSeq, CancellationToken ct = default) =>
        _db.Messages.AsNoTracking().CountAsync(
            message => message.ConversationId == conversationId
                       && message.Kind == MessageKind.Human
                       && (message.SenderRole == SenderRole.Manager || message.SenderRole == SenderRole.Admin)
                       && message.Seq > clientReadSeq,
            ct);

    public async Task<MessageListPage> ListMessagesAsync(
        Guid conversationId,
        MessageWindow window,
        CancellationToken ct = default)
    {
        var limit = window.Limit < 1 ? 1 : window.Limit;
        var query = _db.Messages.AsNoTracking().Where(message => message.ConversationId == conversationId);
        if (window.BookingId is Guid bookingId)
            query = query.Where(message => message.BookingId == bookingId);
        else if (window.WithoutBooking)
            query = query.Where(message => message.BookingId == null);

        List<ChatMessage> items;
        if (window.BeforeSeq is long before)
        {
            items = await query.Where(message => message.Seq < before)
                .OrderByDescending(message => message.Seq)
                .Take(limit)
                .ToListAsync(ct);
            items.Reverse();
        }
        else if (window.AfterSeq is long after)
        {
            items = await query.Where(message => message.Seq > after)
                .OrderBy(message => message.Seq)
                .Take(limit)
                .ToListAsync(ct);
        }
        else if (window.AroundSeq is long around)
        {
            items = await LoadAroundAsync(query, around, limit, ct);
        }
        else
        {
            items = await query.OrderByDescending(message => message.Seq)
                .Take(limit)
                .ToListAsync(ct);
            items.Reverse();
        }

        return await WithEdgesAsync(query, items, window, ct);
    }

    public async Task<ChatConversation?> AdvanceReadAsync(
        Guid conversationId,
        ConversationReadSide side,
        long upToSeq,
        Guid readerId,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var conversation = await _db.Conversations.SingleOrDefaultAsync(item => item.Id == conversationId, ct);
        if (conversation is null)
        {
            await tx.CommitAsync(ct);
            return null;
        }

        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM chat_conversations WHERE id = {conversation.Id} FOR UPDATE",
            ct);
        await _db.Entry(conversation).ReloadAsync(ct);
        conversation.AdvanceRead(side, upToSeq, readerId, UtcFrom(_clock));
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return conversation;
    }

    public async Task RememberClientNamesAsync(
        IReadOnlyDictionary<Guid, string> namesByConversationId,
        CancellationToken ct = default)
    {
        if (namesByConversationId.Count == 0)
            return;

        var ids = namesByConversationId.Keys.ToList();
        var rows = await _db.Conversations.Where(conversation => ids.Contains(conversation.Id)).ToListAsync(ct);
        foreach (var row in rows)
        {
            if (namesByConversationId.TryGetValue(row.Id, out var name))
                row.RememberClientName(name);
        }

        await _db.SaveChangesAsync(ct);
    }

    private static async Task<List<ChatMessage>> LoadAroundAsync(
        IQueryable<ChatMessage> query,
        long around,
        int limit,
        CancellationToken ct)
    {
        var olderBudget = (limit - 1) / 2;
        var newerBudget = limit - 1 - olderBudget;
        var olderInclusive = await query.Where(message => message.Seq <= around)
            .OrderByDescending(message => message.Seq)
            .Take(olderBudget + 1)
            .ToListAsync(ct);
        olderInclusive.Reverse();

        if (olderInclusive.Count == 0)
        {
            return await query.OrderBy(message => message.Seq).Take(limit).ToListAsync(ct);
        }

        var deficit = olderBudget + 1 - olderInclusive.Count;
        var anchorSeq = olderInclusive[^1].Seq;
        var newer = await query.Where(message => message.Seq > anchorSeq)
            .OrderBy(message => message.Seq)
            .Take(newerBudget + deficit)
            .ToListAsync(ct);

        var combined = olderInclusive.Concat(newer).ToList();
        if (combined.Count >= limit)
            return combined;

        var oldestInWindow = combined[0].Seq;
        var moreOlder = await query.Where(message => message.Seq < oldestInWindow)
            .OrderByDescending(message => message.Seq)
            .Take(limit - combined.Count)
            .ToListAsync(ct);
        moreOlder.Reverse();
        moreOlder.AddRange(combined);
        return moreOlder;
    }

    private static async Task<MessageListPage> WithEdgesAsync(
        IQueryable<ChatMessage> query,
        List<ChatMessage> items,
        MessageWindow window,
        CancellationToken ct)
    {
        if (items.Count == 0)
        {
            var hasMoreBefore = false;
            var hasMoreAfter = false;
            if (window.BeforeSeq is long beforeSeq)
                hasMoreAfter = await query.AnyAsync(message => message.Seq >= beforeSeq, ct);
            else if (window.AfterSeq is long afterSeq)
                hasMoreBefore = await query.AnyAsync(message => message.Seq <= afterSeq, ct);

            return new MessageListPage(items, hasMoreBefore, hasMoreAfter);
        }

        var first = items[0].Seq;
        var last = items[^1].Seq;
        var hasBefore = await query.AnyAsync(message => message.Seq < first, ct);
        var hasAfter = await query.AnyAsync(message => message.Seq > last, ct);
        return new MessageListPage(items, hasBefore, hasAfter);
    }

    private static DateTime UtcFrom(TimeProvider clock)
    {
        var utc = clock.GetUtcNow().UtcDateTime;
        return utc.Kind == DateTimeKind.Utc ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
    }
}
