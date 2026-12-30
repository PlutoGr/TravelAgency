using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using TravelAgency.Supplier.Application.Search;
using TravelAgency.Supplier.Domain.Entities;

namespace TravelAgency.Supplier.Infrastructure.Search;

public sealed class HotSessionCache(IOptions<SearchOptions> options, TimeProvider clock)
{
    private readonly ConcurrentDictionary<Guid, CacheEntry> _sessions = new();
    private readonly ConcurrentDictionary<string, Guid> _byQuery = new(StringComparer.Ordinal);

    public bool TryGet(Guid id, out SearchSession session)
    {
        session = null!;
        if (!_sessions.TryGetValue(id, out var entry))
            return false;
        if (entry.Session.ExpiresAt <= clock.GetUtcNow())
        {
            Remove(id);
            return false;
        }

        entry.LastAccess = clock.GetUtcNow();
        session = entry.Session;
        return true;
    }

    public bool TryGetByQuery(string queryKey, out SearchSession session)
    {
        session = null!;
        if (!_byQuery.TryGetValue(queryKey, out var id))
            return false;
        return TryGet(id, out session);
    }

    public void Put(SearchSession session)
    {
        var now = clock.GetUtcNow();
        _sessions[session.Id] = new CacheEntry(session, now);
        _byQuery[session.QueryKey] = session.Id;
        EvictIfNeeded();
    }

    public void PutIfNewer(SearchSession session)
    {
        var now = clock.GetUtcNow();
        _sessions.AddOrUpdate(
            session.Id,
            _ => new CacheEntry(session, now),
            (_, existing) => KeepCurrent(existing.Session, session)
                ? Touch(existing, now)
                : new CacheEntry(session, now));
        _byQuery[session.QueryKey] = session.Id;
        EvictIfNeeded();
    }

    private static CacheEntry Touch(CacheEntry entry, DateTimeOffset now)
    {
        entry.LastAccess = now;
        return entry;
    }

    private static bool KeepCurrent(SearchSession current, SearchSession incoming)
    {
        if (IsTerminal(current.Status) && !IsTerminal(incoming.Status))
            return true;
        return incoming.Progress < current.Progress;
    }

    private static bool IsTerminal(string status) => status is "completed" or "failed";

    public void Remove(Guid id)
    {
        if (_sessions.TryRemove(id, out var entry))
            _byQuery.TryRemove(entry.Session.QueryKey, out _);
    }

    private void EvictIfNeeded()
    {
        var limit = Math.Max(1, options.Value.HotSessionLimit);
        while (_sessions.Count > limit)
        {
            var oldest = _sessions.Values.OrderBy(e => e.LastAccess).FirstOrDefault();
            if (oldest is null)
                break;
            Remove(oldest.Session.Id);
        }
    }

    private sealed class CacheEntry(SearchSession session, DateTimeOffset lastAccess)
    {
        public SearchSession Session { get; } = session;
        public DateTimeOffset LastAccess { get; set; } = lastAccess;
    }
}
