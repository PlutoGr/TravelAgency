namespace TravelAgency.Supplier.Domain.Entities;

public sealed class SourceBudgetDay
{
    public Guid SourceId { get; set; }
    public DateOnly Day { get; set; }
    public string Share { get; set; } = string.Empty;
    public int Used { get; set; }
}
