namespace TravelAgency.Media.Application.Exceptions;

public sealed class UserDirectoryUnavailableException(string message) : Exception(message);

public sealed class UploadRateLimitException(string message) : Exception(message);
