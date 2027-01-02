using TravelAgency.Supplier.Application.Adapters;
using TravelAgency.Supplier.Domain.Sources;

namespace TravelAgency.Supplier.Application.Hosting;

public enum BudgetShareKind
{
    Visitors,
    Background,
    Actualization
}

public static class BudgetShareKindExtensions
{
    public static string ToStoreName(this BudgetShareKind share) => share switch
    {
        BudgetShareKind.Visitors => BudgetShareNames.Visitors,
        BudgetShareKind.Background => BudgetShareNames.Background,
        BudgetShareKind.Actualization => BudgetShareNames.Actualization,
        _ => throw new ArgumentOutOfRangeException(nameof(share), share, null)
    };
}

public sealed record SourceCallResult<T>(T Value, int RequestsUsed);

public interface ISourceHost
{
    Task<T> ExecuteAsync<T>(
        Guid sourceId,
        BudgetShareKind share,
        string method,
        SourceCapabilities requiredCapability,
        Func<ISourceAdapter, CancellationToken, Task<T>> call,
        CancellationToken cancellationToken,
        int reservedStarts = 1);

    Task<Guid> StartRunAsync(Guid sourceId, string jobKind, CancellationToken cancellationToken);

    Task ReloadAsync(CancellationToken cancellationToken);
}

public interface ISourceCredentialReader
{
    string? Get(string sourceCode, string key);
    bool ContainsSecret(string sourceCode, string? text);
    string? Redact(string sourceCode, string? text);
}

public interface ISourceRegistry
{
    ISourceAdapter? FindAdapter(string adapterType);
    IReadOnlyList<ISourceAdapter> Adapters { get; }
}
