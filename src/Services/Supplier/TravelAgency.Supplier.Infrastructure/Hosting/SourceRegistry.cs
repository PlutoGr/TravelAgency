using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Application.Hosting;

namespace TravelAgency.Supplier.Infrastructure.Hosting;

public sealed class SourceRegistry(IEnumerable<ISourceAdapter> adapters) : ISourceRegistry
{
    private readonly IReadOnlyDictionary<string, ISourceAdapter> _adapters = adapters
        .GroupBy(a => a.AdapterType, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ISourceAdapter> Adapters => _adapters.Values.ToList();

    public ISourceAdapter? FindAdapter(string adapterType)
        => _adapters.TryGetValue(adapterType, out var adapter) ? adapter : null;
}
