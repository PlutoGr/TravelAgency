namespace TravelAgency.Identity.Application.Exceptions;

public sealed class ServiceUnavailableException : AppException
{
    public ServiceUnavailableException(string message) : base(message, 503) { }
}
