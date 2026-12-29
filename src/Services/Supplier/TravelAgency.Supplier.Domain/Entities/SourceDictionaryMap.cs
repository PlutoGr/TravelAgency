namespace TravelAgency.Supplier.Domain.Entities;

public sealed class SourceDictionaryMap
{
    public Guid Id { get; set; }
    public Guid SourceId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string SourceCode { get; set; } = string.Empty;
    public string? SourceName { get; set; }
    public Guid? TargetId { get; set; }
    public string State { get; set; } = string.Empty;
}
