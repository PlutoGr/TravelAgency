namespace TravelAgency.Supplier.Adapters;

/// <summary>
/// Сборка переходников. Конкретные переходники добавляются следующими фичами эпика.
/// </summary>
public static class AdapterAssembly
{
    public static string Name => typeof(AdapterAssembly).Assembly.GetName().Name ?? "TravelAgency.Supplier.Adapters";
}
