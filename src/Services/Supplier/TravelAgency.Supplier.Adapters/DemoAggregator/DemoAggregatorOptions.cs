namespace TravelAgency.Supplier.Adapters.DemoAggregator;

/// <summary>Настройки демонстрационного агрегатора. Задержка и доля ошибок в тестах нулевые.</summary>
public sealed class DemoAggregatorOptions
{
    public const int DefaultSeed = 446;

    public int Seed { get; init; } = DefaultSeed;
    public int ResponseLatencyMs { get; init; }
    public double ErrorShare { get; init; }
}
