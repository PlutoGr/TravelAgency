using System.Threading.RateLimiting;

namespace TravelAgency.Gateway.RateLimiting;

/// <summary>
/// Именованные политики "fixed" и "auth" для эндпоинтов с EnableRateLimiting.
/// Партиции совпадают с AddFixedWindowLimiter: один лимитер на имя политики.
/// </summary>
internal sealed class GatewayRateLimitingEndpointLimiters : IAsyncDisposable
{
    private readonly Dictionary<string, PartitionedRateLimiter<HttpContext>> _limiters;

    public GatewayRateLimitingEndpointLimiters(
        int generalLimit,
        TimeSpan generalWindow,
        int authLimit,
        TimeSpan authWindow)
    {
        _limiters = new Dictionary<string, PartitionedRateLimiter<HttpContext>>(StringComparer.Ordinal)
        {
            ["fixed"] = CreateFixedWindow("fixed", generalLimit, generalWindow),
            ["auth"] = CreateFixedWindow("auth", authLimit, authWindow)
        };
    }

    public PartitionedRateLimiter<HttpContext> GetRequired(string policyName)
    {
        if (_limiters.TryGetValue(policyName, out var limiter))
            return limiter;

        throw new InvalidOperationException(
            $"This endpoint requires a rate limiting policy with name {policyName}, but no such policy exists.");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var limiter in _limiters.Values)
            await limiter.DisposeAsync().ConfigureAwait(false);
    }

    private static PartitionedRateLimiter<HttpContext> CreateFixedWindow(
        string policyName,
        int permitLimit,
        TimeSpan window)
        => PartitionedRateLimiter.Create<HttpContext, string>(_ =>
            RateLimitPartition.GetFixedWindowLimiter(
                policyName,
                _ => new FixedWindowRateLimiterOptions
                {
                    AutoReplenishment = true,
                    PermitLimit = permitLimit,
                    Window = window,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    QueueLimit = 0
                }));
}
