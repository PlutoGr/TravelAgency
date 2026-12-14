namespace TravelAgency.Chat.Application.Exceptions;

public sealed class ServiceUnavailableException(string message) : AppException(message, 503);
