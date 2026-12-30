namespace TravelAgency.Supplier.Domain.Entities;

public sealed class SearchSession
{
    public Guid Id { get; set; }
    public string QueryKey { get; set; } = string.Empty;
    public string Query { get; set; } = "{}";
    public string Status { get; set; } = "running";
    public int Progress { get; set; }
    public string SourceStates { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public long NextOfferSeq { get; set; }
}
