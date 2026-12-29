namespace TravelAgency.Supplier.Domain.Entities;

/// <summary>Расход запросов направления за сутки источника и признак «Ждёт очереди».</summary>
public sealed class ShowcaseDirectionDay
{
    public Guid DirectionId { get; set; }
    public Guid SourceId { get; set; }
    public DateOnly Day { get; set; }
    public int RequestsUsed { get; set; }
    public bool Waiting { get; set; }
}
