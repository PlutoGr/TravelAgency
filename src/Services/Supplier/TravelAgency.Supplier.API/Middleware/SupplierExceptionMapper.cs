using Microsoft.AspNetCore.Mvc;
using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Shared.Infrastructure.Middleware;

namespace TravelAgency.Supplier.API.Middleware;

internal sealed class SupplierExceptionMapper : IExceptionMapper
{
    public bool TryMap(Exception exception, HttpContext context, out (int StatusCode, ProblemDetails Details) result)
    {
        ProblemDetails? details = exception switch
        {
            SourceQueueFullException full => QueueFull(context, full),
            SourceBudgetExceededException budget => Problem(context, 429, "Too Many Requests", budget.Message),
            SourceCircuitOpenException open => Problem(context, 503, "Service Unavailable", open.Message),
            SourceUnavailableException unavailable => Problem(context, 503, "Service Unavailable", unavailable.Message),
            SourceRateLimitedException limited => Problem(context, 429, "Too Many Requests", limited.Message),
            SourceContractException contract => Problem(context, 502, "Bad Gateway", contract.Message),
            AppValidationException validation => Problem(context, 400, "Bad Request", validation.Message),
            AppException app => Problem(context, app.StatusCode, Title(app.StatusCode), app.Message),
            UnauthorizedAccessException unauthorized => Problem(context, 401, "Unauthorized", unauthorized.Message),
            NotSupportedException unsupported => Problem(context, 400, "Bad Request", unsupported.Message),
            _ => null
        };

        if (exception is SourceQueueFullException queue)
            context.Response.Headers.RetryAfter = queue.RetryAfterSeconds.ToString();

        result = details is not null ? ((int)(details.Status ?? 500), details) : default;
        return details is not null;
    }

    private static ProblemDetails QueueFull(HttpContext context, SourceQueueFullException exception)
        => Problem(context, 503, "Service Unavailable", exception.Message);

    private static ProblemDetails Problem(HttpContext context, int status, string title, string detail) => new()
    {
        Type = $"https://httpstatuses.io/{status}",
        Title = title,
        Status = status,
        Detail = detail,
        Instance = context.Request.Path
    };

    private static string Title(int status) => status switch
    {
        400 => "Bad Request",
        401 => "Unauthorized",
        404 => "Not Found",
        409 => "Conflict",
        429 => "Too Many Requests",
        503 => "Service Unavailable",
        _ => "Application Error"
    };
}
