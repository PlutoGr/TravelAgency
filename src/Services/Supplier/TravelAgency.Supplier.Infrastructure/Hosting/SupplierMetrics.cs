using System.Diagnostics.Metrics;

namespace TravelAgency.Supplier.Infrastructure.Hosting;

public sealed class SupplierMetrics : IDisposable
{
    public const string MeterName = "TravelAgency.Supplier";

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _requests;
    private readonly Histogram<double> _latency;
    private readonly Counter<long> _budgetUsed;
    private readonly Counter<long> _searchSharedHits;
    private readonly UpDownCounter<long> _searchSessions;
    private readonly Counter<long> _actualize;
    private readonly Counter<long> _offersMerged;
    private double _priceFromExpiredRatio;

    public SupplierMetrics()
    {
        _requests = _meter.CreateCounter<long>("supplier_source_requests_total");
        _latency = _meter.CreateHistogram<double>("supplier_source_latency_ms");
        _budgetUsed = _meter.CreateCounter<long>("supplier_budget_used");
        _searchSharedHits = _meter.CreateCounter<long>("supplier_search_shared_hits_total");
        _searchSessions = _meter.CreateUpDownCounter<long>("supplier_search_sessions_active");
        _actualize = _meter.CreateCounter<long>("supplier_actualize_total");
        _offersMerged = _meter.CreateCounter<long>("supplier_offers_merged_total");
        _meter.CreateObservableGauge("supplier_price_from_expired_ratio", () => _priceFromExpiredRatio);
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

    public void RecordSearchSharedHit() => _searchSharedHits.Add(1);

    public void RecordSearchSessions(long delta) => _searchSessions.Add(delta);

    public void RecordActualize(string outcome)
        => _actualize.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void RecordOfferMerged() => _offersMerged.Add(1);

    public void SetPriceFromExpiredRatio(double ratio) => _priceFromExpiredRatio = ratio;

    public void Dispose() => _meter.Dispose();
}
