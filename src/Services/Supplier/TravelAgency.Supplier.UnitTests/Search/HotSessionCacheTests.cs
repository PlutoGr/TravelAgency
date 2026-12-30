using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using TravelAgency.Supplier.Application.Search;
using TravelAgency.Supplier.Domain.Entities;
using TravelAgency.Supplier.Infrastructure.Search;

namespace TravelAgency.Supplier.UnitTests.Search;

public sealed class HotSessionCacheTests
{
    [Fact]
    public void Put_KeepsHigherProgress_AndDoesNotReopenCompletedSession()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 10, 0, 0, TimeSpan.Zero));
        var cache = new HotSessionCache(Options.Create(new SearchOptions { HotSessionLimit = 8 }), clock);
        var id = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");

        cache.PutIfNewer(Session(id, "running", 40, clock));
        cache.PutIfNewer(Session(id, "running", 70, clock));
        cache.PutIfNewer(Session(id, "running", 50, clock));

        cache.TryGet(id, out var running).Should().BeTrue();
        running.Progress.Should().Be(70);
        running.Status.Should().Be("running");

        cache.Put(Session(id, "completed", 100, clock));
        cache.PutIfNewer(Session(id, "running", 80, clock));

        cache.TryGet(id, out var completed).Should().BeTrue();
        completed.Status.Should().Be("completed");
        completed.Progress.Should().Be(100);

        cache.Put(Session(id, "running", 10, clock));
        cache.TryGet(id, out var reopened).Should().BeTrue();
        reopened.Status.Should().Be("running");
        reopened.Progress.Should().Be(10);
    }

    private static SearchSession Session(Guid id, string status, int progress, FakeTimeProvider clock) => new()
    {
        Id = id,
        QueryKey = "q",
        Query = "{}",
        Status = status,
        Progress = progress,
        SourceStates = "{}",
        CreatedAt = clock.GetUtcNow(),
        ExpiresAt = clock.GetUtcNow().AddMinutes(15)
    };
}
