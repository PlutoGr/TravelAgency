using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace TravelAgency.Gateway.RateLimiting;

/// <summary>
/// Асинхронный ограничитель запросов шлюза.
/// В отличие от встроенного RateLimitingMiddleware вызывает только AcquireAsync
/// и не делает предварительный синхронный AttemptAcquire.
/// </summary>
internal sealed class GatewayRateLimitingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GatewayRateLimitingMiddleware> _logger;
    private readonly PartitionedRateLimiter<HttpContext>? _globalLimiter;
    private readonly GatewayRateLimitingEndpointLimiters _endpointLimiters;
    private readonly Func<OnRejectedContext, CancellationToken, ValueTask>? _onRejected;
    private readonly int _rejectionStatusCode;

    public GatewayRateLimitingMiddleware(
        RequestDelegate next,
        ILogger<GatewayRateLimitingMiddleware> logger,
        IOptions<RateLimiterOptions> options,
        GatewayRateLimitingEndpointLimiters endpointLimiters)
    {
        _next = next;
        _logger = logger;
        _globalLimiter = options.Value.GlobalLimiter;
        _endpointLimiters = endpointLimiters;
        _onRejected = options.Value.OnRejected;
        _rejectionStatusCode = options.Value.RejectionStatusCode;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<DisableRateLimitingAttribute>() is not null)
        {
            await _next(context);
            return;
        }

        var enableRateLimiting = endpoint?.Metadata.GetMetadata<EnableRateLimitingAttribute>();
        if (enableRateLimiting is null && _globalLimiter is null)
        {
            await _next(context);
            return;
        }

        RateLimitLease? globalLease = null;
        RateLimitLease? endpointLease = null;
        try
        {
            if (_globalLimiter is not null)
            {
                globalLease = await _globalLimiter
                    .AcquireAsync(context, permitCount: 1, context.RequestAborted)
                    .ConfigureAwait(false);
                if (!globalLease.IsAcquired)
                {
                    await RejectAsync(context, globalLease).ConfigureAwait(false);
                    return;
                }
            }

            if (enableRateLimiting is not null)
            {
                var endpointLimiter = ResolveEndpointLimiter(enableRateLimiting);
                endpointLease = await endpointLimiter
                    .AcquireAsync(context, permitCount: 1, context.RequestAborted)
                    .ConfigureAwait(false);
                if (!endpointLease.IsAcquired)
                {
                    await RejectAsync(context, endpointLease).ConfigureAwait(false);
                    return;
                }
            }

            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            _logger.LogDebug("The request was canceled.");
        }
        finally
        {
            endpointLease?.Dispose();
            globalLease?.Dispose();
        }
    }

    private PartitionedRateLimiter<HttpContext> ResolveEndpointLimiter(EnableRateLimitingAttribute enableRateLimiting)
    {
        var policyName = enableRateLimiting.PolicyName;
        if (string.IsNullOrEmpty(policyName))
            throw new InvalidOperationException("This endpoint requested a rate limiting policy with a null name.");

        return _endpointLimiters.GetRequired(policyName);
    }

    private async Task RejectAsync(HttpContext context, RateLimitLease lease)
    {
        _logger.LogDebug("Rate limits exceeded, rejecting this request.");
        context.Response.StatusCode = _rejectionStatusCode;

        if (_onRejected is not null)
        {
            await _onRejected(
                    new OnRejectedContext { HttpContext = context, Lease = lease },
                    context.RequestAborted)
                .ConfigureAwait(false);
        }

        if (context.Response.StatusCode == StatusCodes.Status429TooManyRequests
            && !context.Response.Headers.ContainsKey("Retry-After")
            && TryGetRetryAfter(lease, out var retryAfter))
        {
            var seconds = Math.Max(1, (long)Math.Ceiling(retryAfter.TotalSeconds));
            context.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }
    }

    internal static bool TryGetRetryAfter(RateLimitLease lease, out TimeSpan retryAfter)
    {
        if (lease.TryGetMetadata(MetadataName.RetryAfter, out retryAfter))
            return true;

        if (lease.TryGetMetadata("RateLimit.RetryAfter", out var metadata) && metadata is TimeSpan window)
        {
            retryAfter = window;
            return true;
        }

        retryAfter = default;
        return false;
    }
}
