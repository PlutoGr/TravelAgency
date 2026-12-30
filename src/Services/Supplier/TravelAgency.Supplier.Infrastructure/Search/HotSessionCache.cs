using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using TravelAgency.Supplier.Application.Search;
using TravelAgency.Supplier.Domain.Entities;

namespace TravelAgency.Supplier.Infrastructure.Search;

public sealed class HotSessionCache(IOptions<SearchOptions> options, TimeProvider clock)
{
    private readonly ConcurrentDictionary<Guid, CacheEntry> _sessions = new();
    private readonly ConcurrentDictionary<string, Guid> _byQuery = new(StringComparer.Ordinal);
    private readonly object _writeLock = new();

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
        lock (_writeLock)
        {
            var now = clock.GetUtcNow();
            if (_sessions.TryGetValue(session.Id, out var current))
            {
                var cached = current.Session;
                var cachedDone = cached.Status is "completed" or "failed";
                var nextDone = session.Status is "completed" or "failed";
                if ((cachedDone && !nextDone)
                    || (cached.Status == session.Status && cached.Progress > session.Progress))
                    return;
            }

            _sessions[session.Id] = new CacheEntry(session, now);
            _byQuery[session.QueryKey] = session.Id;
            EvictIfNeeded();
        }
    }

    // Возобновляемый поиск начинает новое выполнение; прежнее состояние другого выполнения не сохраняется.
    public void PutResumed(SearchSession session)
    {
        lock (_writeLock)
        {
            if (_sessions.TryGetValue(session.Id, out var current)
                && current.Session.Status is "completed" or "failed")
                _sessions.TryRemove(session.Id, out _);

            Put(session);
        }
    }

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
