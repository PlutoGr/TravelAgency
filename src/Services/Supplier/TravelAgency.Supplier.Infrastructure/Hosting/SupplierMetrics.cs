using System.Diagnostics.Metrics;

namespace TravelAgency.Supplier.Infrastructure.Hosting;

public sealed class SupplierMetrics : IDisposable
{
    public const string MeterName = "TravelAgency.Supplier";

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _requests;
    private readonly Histogram<double> _latency;
    private readonly Counter<long> _budgetUsed;

    public SupplierMetrics()
    {
        _requests = _meter.CreateCounter<long>("supplier_source_requests_total");
        _latency = _meter.CreateHistogram<double>("supplier_source_latency_ms");
        _budgetUsed = _meter.CreateCounter<long>("supplier_budget_used");
    }

    public void RecordRequest(string source, string method, string outcome, double latencyMs)
    {
        _requests.Add(1, new KeyValuePair<string, object?>("source", source),
            new KeyValuePair<string, object?>("method", method),
            new KeyValuePair<string, object?>("outcome", outcome));
        _latency.Record(latencyMs, new KeyValuePair<string, object?>("source", source),
            new KeyValuePair<string, object?>("method", method));
    }

    public void RecordBudget(string source, string share)
        => _budgetUsed.Add(1, new KeyValuePair<string, object?>("source", source),
            new KeyValuePair<string, object?>("share", share));

    public void Dispose() => _meter.Dispose();
}
