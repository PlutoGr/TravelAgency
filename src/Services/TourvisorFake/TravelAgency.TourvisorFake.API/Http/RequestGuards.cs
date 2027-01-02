using Microsoft.Extensions.Options;
using TravelAgency.TourvisorFake.API.Options;

namespace TravelAgency.TourvisorFake.API.Http;

internal sealed class RequestGuardMiddleware(RequestDelegate next, IOptions<TourvisorFakeOptions> options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var opts = options.Value;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(opts.RequestTimeoutSeconds));
        var original = context.RequestAborted;
        context.RequestAborted = timeout.Token;
        try
        {
            if (context.Request.ContentLength is > 0 and var length && length > opts.MaxRequestBodyBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                await context.Response.WriteAsync("Тело запроса слишком большое.", original);
                return;
            }

            var hasBody = context.Request.ContentLength is > 0
                || context.Request.Headers.ContainsKey("Transfer-Encoding");
            if (hasBody)
            {
                var limited = await ReadLimitedBodyAsync(context, opts.MaxRequestBodyBytes, timeout.Token);
                if (limited is null)
                {
                    if (!context.Response.HasStarted)
                    {
                        context.Response.StatusCode = timeout.IsCancellationRequested && !original.IsCancellationRequested
                            ? StatusCodes.Status408RequestTimeout
                            : StatusCodes.Status413PayloadTooLarge;
                        await context.Response.WriteAsync("Тело запроса отклонено.", original);
                    }

                    return;
                }
            }

            if (opts.TestRequestDelayMs > 0 && context.Request.Path.StartsWithSegments("/search/api/v1"))
                await Task.Delay(opts.TestRequestDelayMs, timeout.Token);

            await next(context);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !original.IsCancellationRequested)
        {
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status408RequestTimeout;
                await context.Response.WriteAsync("Истекло время запроса.", original);
            }
        }
        finally
        {
            context.RequestAborted = original;
        }
    }

    private static async Task<byte[]?> ReadLimitedBodyAsync(HttpContext context, int maxBytes, CancellationToken ct)
    {
        if (context.Request.ContentLength == 0)
            return [];

        context.Request.EnableBuffering();
        var buffer = new byte[Math.Min(8192, maxBytes + 1)];
        var total = 0;
        using var ms = new MemoryStream();
        while (true)
        {
            var read = await context.Request.Body.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
            if (read == 0)
                break;
            total += read;
            if (total > maxBytes)
                return null;
            ms.Write(buffer, 0, read);
        }

        context.Request.Body.Position = 0;
        return ms.ToArray();
    }
}

internal static class AuthGuard
{
    public static bool IsAuthorized(HttpRequest request, string expectedToken)
    {
        if (!request.Headers.TryGetValue("Authorization", out var header))
            return false;
        var value = header.ToString();
        const string prefix = "Bearer ";
        if (!value.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        var token = value[prefix.Length..];
        return token.Length > 0 && string.Equals(token, expectedToken, StringComparison.Ordinal);
    }
}
