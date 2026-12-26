using System.Net;
using Microsoft.AspNetCore.Mvc;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Domain.Exceptions;
using TravelAgency.Shared.Infrastructure.Middleware;

namespace TravelAgency.Media.API.Middleware;

internal sealed class MediaExceptionMapper : IExceptionMapper
{
    public bool TryMap(Exception exception, HttpContext context, out (int StatusCode, ProblemDetails Details) result)
    {
        ProblemDetails? details = exception switch
        {
            ValidationException validationEx => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Validation Error",
                Detail = validationEx.Message,
                Instance = context.Request.Path,
                Extensions = { ["errors"] = validationEx.Errors }
            },
            MediaNotFoundException notFoundEx => MapNotFound(context, notFoundEx),
            MediaAccessDeniedException accessDeniedEx => new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Forbidden",
                Detail = accessDeniedEx.Message,
                Instance = context.Request.Path
            },
            MediaFileNotReadyException notReadyEx => MapNotReady(context, notReadyEx),
            MediaChatAttachmentSentException sentEx => new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Conflict",
                Detail = sentEx.Message,
                Instance = context.Request.Path
            },
            ChatDirectoryUnavailableException => new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Service Unavailable",
                Detail = "Сервис чата недоступен.",
                Instance = context.Request.Path
            },
            UploadRateLimitException rateEx => new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too Many Requests",
                Detail = rateEx.Message,
                Instance = context.Request.Path
            },
            UserDirectoryUnavailableException or UploadReservationUnavailableException => new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Service Unavailable",
                Detail = exception.Message,
                Instance = context.Request.Path
            },
            _ => null
        };

        result = details is not null ? ((int)(details.Status ?? (int)HttpStatusCode.InternalServerError), details) : default;
        return details is not null;
    }

    private static ProblemDetails MapNotFound(HttpContext context, MediaNotFoundException notFoundEx)
    {
        // A draft photo is 404 until publish. Do not let a shared cache remember that 404.
        context.Response.Headers.CacheControl = MediaCacheControl.NoStore;
        return new ProblemDetails
        {
            Status = StatusCodes.Status404NotFound,
            Title = "Not Found",
            Detail = notFoundEx.Message,
            Instance = context.Request.Path
        };
    }

    private static ProblemDetails MapNotReady(HttpContext context, MediaFileNotReadyException notReadyEx)
    {
        context.Response.Headers.CacheControl = MediaCacheControl.NoStore;
        return new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "Conflict",
            Detail = notReadyEx.Message,
            Instance = context.Request.Path
        };
    }
}
