using TravelAgency.TourvisorFake.API.Options;

namespace TravelAgency.TourvisorFake.API.Search;

internal enum SearchLookup
{
    Found,
    Missing,
    Expired
}

internal sealed class SearchStore(TimeProvider clock, TourvisorFakeOptions options)
{
    private readonly object _gate = new();
    private readonly Dictionary<int, SearchSession> _active = [];
    private readonly LinkedList<int> _expired = [];
    private readonly HashSet<int> _expiredSet = [];
    private int _nextId = 1;

    public int ActiveCount
    {
        get { lock (_gate) return _active.Count; }
    }

    public int ExpiredCount
    {
        get { lock (_gate) return _expired.Count; }
    }

    public bool TryStart(SearchQuery query, out int searchId)
    {
        lock (_gate)
        {
            ExpireUnlocked();
            if (_active.Count >= options.MaxActiveSearches)
            {
                searchId = 0;
                return false;
            }

            searchId = _nextId++;
            _active[searchId] = new SearchSession
            {
                SearchId = searchId,
                Query = query,
                StartedAt = clock.GetUtcNow()
            };
            return true;
        }
    }

    public SearchLookup TryGet(int searchId, out SearchSession? session)
    {
        lock (_gate)
        {
            ExpireUnlocked();
            if (_active.TryGetValue(searchId, out session))
                return SearchLookup.Found;
            session = null;
            return _expiredSet.Contains(searchId) ? SearchLookup.Expired : SearchLookup.Missing;
        }
    }

    public int Progress(SearchSession session)
    {
        var elapsed = clock.GetUtcNow() - session.StartedAt;
        if (elapsed < options.FirstResultsDelay)
            return 0;
        if (elapsed >= options.CompletionDelay)
            return 100;
        var span = (options.CompletionDelay - options.FirstResultsDelay).TotalMilliseconds;
        if (span <= 0)
            return 100;
        var done = (elapsed - options.FirstResultsDelay).TotalMilliseconds / span;
        var progress = 1 + (int)Math.Floor(done * 98);
        return Math.Clamp(progress, 1, 99);
    }

    public int TimePassedSeconds(SearchSession session)
    {
        var seconds = (int)Math.Floor((clock.GetUtcNow() - session.StartedAt).TotalSeconds);
        return Math.Max(0, seconds);
    }

    private void ExpireUnlocked()
    {
        var now = clock.GetUtcNow();
        var ttl = TimeSpan.FromMinutes(options.SearchTtlMinutes);
        var expiredIds = _active.Values
            .Where(s => now - s.StartedAt >= ttl)
            .Select(s => s.SearchId)
            .ToArray();
        foreach (var id in expiredIds)
        {
            _active.Remove(id);
            if (_expiredSet.Add(id))
                _expired.AddLast(id);
        }

        while (_expired.Count > options.ExpiredSearchRecords)
        {
            var oldest = _expired.First!.Value;
            _expired.RemoveFirst();
            _expiredSet.Remove(oldest);
        }
    }
}
