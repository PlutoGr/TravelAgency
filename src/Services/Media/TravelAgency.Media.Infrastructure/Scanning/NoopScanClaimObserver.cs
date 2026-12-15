using TravelAgency.Media.Application.Interfaces;

namespace TravelAgency.Media.Infrastructure.Scanning;

public sealed class NoopScanClaimObserver : IScanClaimObserver
{
    public Task BeforeClaimAsync() => Task.CompletedTask;

    public void OnClaimAttempted()
    {
    }
}
