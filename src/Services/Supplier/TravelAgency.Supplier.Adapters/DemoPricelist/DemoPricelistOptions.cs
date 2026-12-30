namespace TravelAgency.Supplier.Adapters.DemoPricelist;

/// <summary>Настройки демонстрационного прайс-листа. Задержка и доля ошибок в тестах нулевые.</summary>
public sealed class DemoPricelistOptions
{
    public const int DefaultSeed = 451;

    public int Seed { get; init; } = DefaultSeed;
    public int ResponseLatencyMs { get; init; }
    public double ErrorShare { get; init; }
}
