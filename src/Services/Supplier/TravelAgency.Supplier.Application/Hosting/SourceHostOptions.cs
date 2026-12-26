namespace TravelAgency.Supplier.Application.Hosting;

public sealed class SourceHostOptions
{
    public const string SectionName = "SupplierHost";

    public int AdapterTimeoutSeconds { get; set; } = 30;
    public int SearchTimeoutSeconds { get; set; } = 30;
    public int QueueCapacity { get; set; } = 100;
    public int QueueRetryAfterSeconds { get; set; } = 5;
    public int[] RetryDelaysSeconds { get; set; } = [2, 4, 8];
    public int MaxRetries { get; set; } = 3;
    public int BreakerFailureThreshold { get; set; } = 3;
    public int BreakerOpenMinutes { get; set; } = 10;
    public int RunRetentionDays { get; set; } = 90;
    public int BackgroundShareReleaseHour { get; set; } = 18;
}
