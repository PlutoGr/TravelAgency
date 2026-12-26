namespace TravelAgency.Supplier.Domain.Sources;

public static class RunStatuses
{
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
}

public static class SourceErrorKinds
{
    public const string Unavailable = "unavailable";
    public const string RateLimited = "rate_limited";
    public const string Contract = "contract";
    public const string Timeout = "timeout";
    public const string Budget = "budget";
    public const string CircuitOpen = "circuit_open";
    public const string QueueFull = "queue_full";
    public const string Disabled = "disabled";
}
