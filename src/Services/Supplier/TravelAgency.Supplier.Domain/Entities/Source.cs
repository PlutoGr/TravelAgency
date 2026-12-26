namespace TravelAgency.Supplier.Domain.Entities;

/// <summary>Зарегистрированный источник. Ключи и пароли в этой таблице не хранятся.</summary>
public sealed class Source
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Kind { get; set; } = "demo";
    public string AdapterType { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public int Priority { get; set; } = 90;
    public int PerMinuteLimit { get; set; } = 60;
    public int MaxConcurrentSearches { get; set; } = 8;
    public int DailyBudget { get; set; } = 3000;
    public string BudgetShares { get; set; } = """{"visitors":60,"background":25,"actualization":15}""";
    public string BudgetTimezone { get; set; } = "Europe/Moscow";
    public DateTimeOffset? DisabledUntil { get; set; }
    public int ConsecutiveFailures { get; set; }

    public ICollection<SourceSchedule> Schedules { get; set; } = new List<SourceSchedule>();
}
