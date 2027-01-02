namespace TravelAgency.TourvisorFake.API.Http;

internal sealed class MinuteRateLimiter(TimeProvider clock)
{
    private readonly object _gate = new();
    private DateTimeOffset _windowStart = DateTimeOffset.MinValue;
    private int _count;

    public bool TryAcquire(int limit, out int retryAfterSeconds)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            if (_windowStart == DateTimeOffset.MinValue || now - _windowStart >= TimeSpan.FromMinutes(1))
            {
                _windowStart = now;
                _count = 0;
            }

            if (_count >= limit)
            {
                var remain = TimeSpan.FromMinutes(1) - (now - _windowStart);
                retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(remain.TotalSeconds));
                return false;
            }

            _count++;
            retryAfterSeconds = 0;
            return true;
        }
    }
}

internal sealed class RateLimitState(TimeProvider clock)
{
    public MinuteRateLimiter Dictionaries { get; } = new(clock);
    public MinuteRateLimiter Search { get; } = new(clock);
}
