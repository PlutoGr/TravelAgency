namespace TravelAgency.Supplier.Adapters;

/// <summary>
/// Сборка переходников. Первый переходник: demo-aggregator.
/// </summary>
public static class AdapterAssembly
{
    public static string Name => typeof(AdapterAssembly).Assembly.GetName().Name ?? "TravelAgency.Supplier.Adapters";
}
