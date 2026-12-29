using System.Collections.Concurrent;

namespace TravelAgency.Supplier.Infrastructure.Search;

public sealed class ActualizeRateLimiter(TimeProvider clock)
{
    private readonly ConcurrentDictionary<Guid, Queue<DateTimeOffset>> _hits = new();

    public bool TryAcquire(Guid userId, int limit)
    {
        var now = clock.GetUtcNow();
        var windowStart = now.AddMinutes(-1);
        var queue = _hits.GetOrAdd(userId, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            while (queue.Count > 0 && queue.Peek() <= windowStart)
                queue.Dequeue();
            if (queue.Count >= limit)
                return false;
            queue.Enqueue(now);
            return true;
        }
    }
}
