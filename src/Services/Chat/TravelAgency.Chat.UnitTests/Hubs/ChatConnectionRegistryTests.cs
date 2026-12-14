using FluentAssertions;
using TravelAgency.Chat.API.Hubs;
using Xunit;

namespace TravelAgency.Chat.UnitTests.Hubs;

/// <summary>ТК-20: параллельные подключения одного пользователя не теряют и не повторяют переходы.</summary>
public class ChatConnectionRegistryTests
{
    private static readonly DateTimeOffset Moment = new(2026, 4, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Tk20_ParallelConnectAndDisconnect_AlternatesEdgesAndRecordsEachClose()
    {
        var clock = new FixedClock(Moment);
        var registry = new ChatConnectionRegistry(clock);
        var userId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var parallel = Collect(registry, userId, parallel: true);

        registry.ConnectionCount(userId).Should().Be(0);
        AssertAlternating(parallel);
        parallel.Count(change => change.RecordVisit).Should().Be(parallel.Count(change => !change.UserOnline));
        registry.Visits.Should().Be(parallel.Count(change => change.RecordVisit));
        registry.UserOnlineEdges.Should().Be(parallel.Count(change => change.UserOnline));
        registry.UserOfflineEdges.Should().Be(parallel.Count(change => !change.UserOnline));

        var beforeVisits = registry.Visits;
        var sequential = Collect(registry, userId, parallel: false);
        sequential.Should().HaveCount(200);
        sequential.Count(change => change.UserOnline).Should().Be(100);
        sequential.Count(change => change.RecordVisit).Should().Be(100);
        AssertAlternating(sequential);
        registry.ConnectionCount(userId).Should().Be(0);
        registry.Visits.Should().Be(beforeVisits + 100);
        sequential.Should().OnlyContain(change => change.LastSeenAt == null || change.LastSeenAt == Moment.UtcDateTime);
    }

    private static List<ChatConnectionChange> Collect(ChatConnectionRegistry registry, Guid userId, bool parallel)
    {
        var changes = new System.Collections.Concurrent.ConcurrentBag<ChatConnectionChange>();

        void One(int index)
        {
            var connectionId = $"{(parallel ? "p" : "s")}-{index}";
            var up = registry.Track(userId, connectionId, ChatConnectionKind.Client);
            if (up is not null)
                changes.Add(up);
            var down = registry.Untrack(userId, connectionId);
            if (down is not null)
                changes.Add(down);
        }

        if (parallel)
            Parallel.For(0, 100, One);
        else
        {
            for (var index = 0; index < 100; index++)
                One(index);
        }

        var ordered = changes.OrderBy(change => change.Sequence).ToList();
        ordered.Select(change => change.Sequence).Should().OnlyHaveUniqueItems();
        if (ordered.Count > 1)
        {
            for (var index = 1; index < ordered.Count; index++)
                ordered[index].Sequence.Should().Be(ordered[index - 1].Sequence + 1);
        }

        return ordered;
    }

    private static void AssertAlternating(IReadOnlyList<ChatConnectionChange> changes)
    {
        changes.Should().NotBeEmpty();
        changes.Should().OnlyContain(change => change.NotifyUser);
        for (var index = 0; index < changes.Count; index++)
            changes[index].UserOnline.Should().Be(index % 2 == 0);
        changes[^1].UserOnline.Should().BeFalse();
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
