using System.Threading.RateLimiting;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using StackExchange.Redis;
using TravelAgency.Gateway.RateLimiting;
using Xunit;

namespace TravelAgency.Gateway.Tests.RateLimiting;

public class RedisFixedWindowRateLimiterTests
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);

    [Fact]
    public async Task AcquireAsync_WhenCountWithinLimit_AcquiresLease()
    {
        var (limiter, db) = CreateLimiter(permitLimit: 5, failOpen: true, scriptCount: 1);
        await using (limiter)
        {
            using var lease = await limiter.AcquireAsync(1);

            Assert.True(lease.IsAcquired);
            await db.Received(1).ScriptEvaluateAsync(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>());
            db.DidNotReceive().ScriptEvaluate(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>());
        }
    }

    [Fact]
    public async Task AcquireAsync_WhenCountExceedsLimit_DeniesLeaseAndSetsRetryAfter()
    {
        var (limiter, _) = CreateLimiter(permitLimit: 2, failOpen: true, scriptCount: 3);
        await using (limiter)
        {
            using var lease = await limiter.AcquireAsync(1);

            Assert.False(lease.IsAcquired);
            Assert.True(lease.TryGetMetadata("RateLimit.RetryAfter", out var metadata));
            Assert.Equal(Window, metadata);
        }
    }

    [Fact]
    public async Task AcquireAsync_ConcurrentBurst_UsesAsyncEvaluateAndEnforcesLimit()
    {
        const int burstSize = 36;
        const int permitLimit = 20;
        var current = 0L;
        var inFlight = 0;
        var maxInFlight = 0;
        var (limiter, db) = CreateLimiter(permitLimit, failOpen: true, scriptCount: 0);
        db.ScriptEvaluateAsync(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>())
            .Returns(async _ =>
            {
                var now = Interlocked.Increment(ref inFlight);
                UpdateMax(ref maxInFlight, now);
                try
                {
                    await Task.Delay(25);
                    var count = Interlocked.Increment(ref current);
                    return RedisResult.Create((RedisValue)count);
                }
                finally
                {
                    Interlocked.Decrement(ref inFlight);
                }
            });

        await using (limiter)
        {
            var leases = await Task.WhenAll(
                Enumerable.Range(0, burstSize).Select(_ => limiter.AcquireAsync(1).AsTask()));

            try
            {
                Assert.Equal(permitLimit, leases.Count(lease => lease.IsAcquired));
                Assert.Equal(burstSize - permitLimit, leases.Count(lease => !lease.IsAcquired));
                Assert.True(maxInFlight > 1);
                await db.Received(burstSize).ScriptEvaluateAsync(
                    Arg.Any<string>(),
                    Arg.Any<RedisKey[]>(),
                    Arg.Any<RedisValue[]>(),
                    Arg.Any<CommandFlags>());
                db.DidNotReceive().ScriptEvaluate(
                    Arg.Any<string>(),
                    Arg.Any<RedisKey[]>(),
                    Arg.Any<RedisValue[]>(),
                    Arg.Any<CommandFlags>());
            }
            finally
            {
                foreach (var lease in leases)
                    lease.Dispose();
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AcquireAsync_WhenRedisException_HonorsFailOpenFlag(bool failOpen)
    {
        var (limiter, db) = CreateLimiter(permitLimit: 5, failOpen, scriptCount: 1);
        db.ScriptEvaluateAsync(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>())
            .ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "redis unavailable"));

        await using (limiter)
        {
            using var lease = await limiter.AcquireAsync(1);
            Assert.Equal(failOpen, lease.IsAcquired);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AcquireAsync_WhenRedisTimeoutException_HonorsFailOpenFlag(bool failOpen)
    {
        var (limiter, db) = CreateLimiter(permitLimit: 5, failOpen, scriptCount: 1);
        db.ScriptEvaluateAsync(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>())
            .ThrowsAsync(new RedisTimeoutException("Timeout performing EVAL", CommandStatus.WaitingToBeSent));

        await using (limiter)
        {
            using var lease = await limiter.AcquireAsync(1);
            Assert.Equal(failOpen, lease.IsAcquired);
        }
    }

    [Fact]
    public void AttemptAcquire_WhenCountWithinLimit_AcquiresLease()
    {
        var redis = Substitute.For<IConnectionMultiplexer>();
        var db = Substitute.For<IDatabase>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(db);
        db.ScriptEvaluate(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>())
            .Returns(RedisResult.Create((RedisValue)1L));

        using var limiter = new RedisFixedWindowRateLimiter(redis, "127.0.0.1:global", permitLimit: 5, Window);
        using var lease = limiter.AttemptAcquire(1);

        Assert.True(lease.IsAcquired);
        db.Received(1).ScriptEvaluate(
            Arg.Any<string>(),
            Arg.Any<RedisKey[]>(),
            Arg.Any<RedisValue[]>(),
            Arg.Any<CommandFlags>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AttemptAcquire_WhenRedisException_HonorsFailOpenFlag(bool failOpen)
    {
        var redis = Substitute.For<IConnectionMultiplexer>();
        var db = Substitute.For<IDatabase>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(db);
        db.ScriptEvaluate(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>())
            .Throws(new RedisTimeoutException("Timeout performing EVAL", CommandStatus.WaitingToBeSent));

        using var limiter = new RedisFixedWindowRateLimiter(redis, "127.0.0.1:global", permitLimit: 5, Window, failOpen);
        using var lease = limiter.AttemptAcquire(1);

        Assert.Equal(failOpen, lease.IsAcquired);
    }

    private static (RedisFixedWindowRateLimiter Limiter, IDatabase Database) CreateLimiter(
        int permitLimit,
        bool failOpen,
        long scriptCount)
    {
        var redis = Substitute.For<IConnectionMultiplexer>();
        var db = Substitute.For<IDatabase>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(db);
        db.ScriptEvaluateAsync(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>())
            .Returns(Task.FromResult(RedisResult.Create((RedisValue)scriptCount)));

        var limiter = new RedisFixedWindowRateLimiter(redis, "127.0.0.1:global", permitLimit, Window, failOpen);
        return (limiter, db);
    }

    private static void UpdateMax(ref int target, int value)
    {
        int snapshot;
        do
        {
            snapshot = target;
            if (value <= snapshot)
                return;
        } while (Interlocked.CompareExchange(ref target, value, snapshot) != snapshot);
    }
}
