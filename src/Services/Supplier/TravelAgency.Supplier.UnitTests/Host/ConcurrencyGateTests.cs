using TravelAgency.Supplier.Infrastructure.Hosting;

namespace TravelAgency.Supplier.UnitTests.Host;

public sealed class ConcurrencyGateTests
{
    [Fact]
    public async Task CancelledWaiter_DoesNotReleaseHeldSlot()
    {
        var gate = new SourceHost.ConcurrencyGate(1);
        await gate.WaitAsync(CancellationToken.None);

        using var cancelled = new CancellationTokenSource();
        var waiter = gate.WaitAsync(cancelled.Token);
        cancelled.Cancel();
        var cancelledWait = async () => await waiter;
        await cancelledWait.Should().ThrowAsync<OperationCanceledException>();

        var entered = 0;
        var second = Task.Run(async () =>
        {
            await gate.WaitAsync(CancellationToken.None);
            Interlocked.Increment(ref entered);
            gate.Release();
        });

        await Task.Delay(40);
        entered.Should().Be(0);

        gate.Release();
        await second;
        entered.Should().Be(1);
    }

    [Fact]
    public async Task ConcurrentCancelAndRelease_DoesNotExceedLimit()
    {
        var gate = new SourceHost.ConcurrencyGate(2);
        var current = 0;
        var peak = 0;
        var workers = Enumerable.Range(0, 40).Select(async i =>
        {
            using var cts = new CancellationTokenSource();
            var wait = gate.WaitAsync(cts.Token);
            if (i % 3 == 0)
                cts.Cancel();
            try
            {
                await wait;
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var now = Interlocked.Increment(ref current);
            int snapshot;
            do
            {
                snapshot = peak;
                if (now <= snapshot)
                    break;
            } while (Interlocked.CompareExchange(ref peak, now, snapshot) != snapshot);

            await Task.Delay(5);
            Interlocked.Decrement(ref current);
            gate.Release();
        });

        await Task.WhenAll(workers);
        peak.Should().BeLessThanOrEqualTo(2);
        current.Should().Be(0);
    }
}
