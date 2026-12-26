namespace TravelAgency.Supplier.Application.Exceptions;

public abstract class AppException(string message, int statusCode) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class NotFoundException(string message) : AppException(message, 404);

public sealed class AppValidationException(string message) : AppException(message, 400);

public sealed class ConflictException(string message) : AppException(message, 409);

public sealed class SourceQueueFullException(string message, int retryAfterSeconds) : AppException(message, 503)
{
    public int RetryAfterSeconds { get; } = retryAfterSeconds;
}

public sealed class SourceBudgetExceededException(string message) : AppException(message, 429);

public sealed class SourceCircuitOpenException(string message) : AppException(message, 503);

public sealed class SourceDisabledException(string message) : AppException(message, 400);
