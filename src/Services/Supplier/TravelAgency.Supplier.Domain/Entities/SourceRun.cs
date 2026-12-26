namespace TravelAgency.Supplier.Domain.Entities;

public sealed class SourceRun
{
    public Guid Id { get; set; }
    public Guid SourceId { get; set; }
    public string JobKind { get; set; } = string.Empty;
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string Status { get; set; } = "running";
    public int ItemsIn { get; set; }
    public int ItemsUpserted { get; set; }
    public int RequestsUsed { get; set; }
    public string? ErrorKind { get; set; }
    public string? ErrorMessage { get; set; }
}
