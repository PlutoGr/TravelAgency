using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using StackExchange.Redis;
using TravelAgency.Gateway.Extensions;
using Xunit;

namespace TravelAgency.Gateway.Tests.RateLimiting;

public class GatewayRateLimitingHttpTests
{
    [Fact]
    public async Task ConcurrentBurst_UsesOnlyAsyncScriptEvaluate()
    {
        const int burstSize = 36;
        var current = 0L;
        var (db, redis) = CreateRedis();
        db.ScriptEvaluateAsync(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>())
            .Returns(async _ =>
            {
                await Task.Delay(25);
                var count = Interlocked.Increment(ref current);
                return RedisResult.Create((RedisValue)count);
            });

        using var host = await StartHostAsync(redis, new Dictionary<string, string?>
        {
            ["RateLimiting:Global:Limit"] = "100",
        });
        var client = host.GetTestClient();

        var responses = await Task.WhenAll(
            Enumerable.Range(0, burstSize).Select(_ => client.GetAsync("/api/v1/media/preview")));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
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

    [Fact]
    public async Task OverLimit_Returns429WithRetryAfter_AndCountsEachRequestOnce()
    {
        var current = 0L;
        var (db, redis) = CreateRedis();
        db.ScriptEvaluateAsync(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>())
            .Returns(_ =>
            {
                var count = Interlocked.Increment(ref current);
                return Task.FromResult(RedisResult.Create((RedisValue)count));
            });

        using var host = await StartHostAsync(redis, new Dictionary<string, string?>
        {
            ["RateLimiting:Global:Limit"] = "2",
        });
        var client = host.GetTestClient();

        var first = await client.GetAsync("/api/v1/media/preview");
        var second = await client.GetAsync("/api/v1/media/preview");
        var limited = await client.GetAsync("/api/v1/media/preview");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.TryGetValues("Retry-After", out var retryAfter));
        Assert.False(string.IsNullOrWhiteSpace(retryAfter.Single()));
        Assert.True(int.Parse(retryAfter.Single()) >= 1);

        await db.Received(3).ScriptEvaluateAsync(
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

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.TooManyRequests)]
    public async Task RedisException_HonorsFailOpenFlag(bool failOpen, HttpStatusCode expected)
    {
        var (db, redis) = CreateRedis();
        db.ScriptEvaluateAsync(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>())
            .ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "redis unavailable"));

        using var host = await StartHostAsync(redis, new Dictionary<string, string?>
        {
            ["RateLimiting:FailOpen"] = failOpen ? "true" : "false",
        });
        var response = await host.GetTestClient().GetAsync("/api/v1/media/preview");

        Assert.Equal(expected, response.StatusCode);
        if (!failOpen)
        {
            Assert.True(response.Headers.Contains("Retry-After"));
        }
        db.DidNotReceive().ScriptEvaluate(
            Arg.Any<string>(),
            Arg.Any<RedisKey[]>(),
            Arg.Any<RedisValue[]>(),
            Arg.Any<CommandFlags>());
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.TooManyRequests)]
    public async Task RedisTimeoutException_HonorsFailOpenFlag(bool failOpen, HttpStatusCode expected)
    {
        var (db, redis) = CreateRedis();
        db.ScriptEvaluateAsync(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>())
            .ThrowsAsync(new RedisTimeoutException("Timeout performing EVAL", CommandStatus.WaitingToBeSent));

        using var host = await StartHostAsync(redis, new Dictionary<string, string?>
        {
            ["RateLimiting:FailOpen"] = failOpen ? "true" : "false",
        });
        var response = await host.GetTestClient().GetAsync("/api/v1/media/preview");

        Assert.Equal(expected, response.StatusCode);
        db.DidNotReceive().ScriptEvaluate(
            Arg.Any<string>(),
            Arg.Any<RedisKey[]>(),
            Arg.Any<RedisValue[]>(),
            Arg.Any<CommandFlags>());
    }

    [Fact]
    public async Task AuthEndpointPolicy_RejectsAfterNamedLimit()
    {
        using var host = await StartHostAsync(redis: null, new Dictionary<string, string?>
        {
            ["RateLimiting:Auth:Limit"] = "1",
            ["RateLimiting:Auth:PeriodSeconds"] = "60",
            ["RateLimiting:Global:Limit"] = "100",
        }, mapPolicyEndpoint: true);
        var client = host.GetTestClient();

        var first = await client.PostAsync("/api/v1/auth/policy-login", new StringContent(string.Empty));
        var limited = await client.PostAsync("/api/v1/auth/policy-login", new StringContent(string.Empty));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.Contains("Retry-After"));
    }

    private static (IDatabase Database, IConnectionMultiplexer Redis) CreateRedis()
    {
        var redis = Substitute.For<IConnectionMultiplexer>();
        var db = Substitute.For<IDatabase>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(db);
        db.ScriptEvaluate(
                Arg.Any<string>(),
                Arg.Any<RedisKey[]>(),
                Arg.Any<RedisValue[]>(),
                Arg.Any<CommandFlags>())
            .Throws(new InvalidOperationException("sync ScriptEvaluate must not be used on the HTTP path"));
        return (db, redis);
    }

    private static async Task<IHost> StartHostAsync(
        IConnectionMultiplexer? redis,
        Dictionary<string, string?> overrides,
        bool mapPolicyEndpoint = false)
    {
        var settings = new Dictionary<string, string?>(overrides);
        if (redis is not null)
            settings["ConnectionStrings:Redis"] = "localhost:6379";

        var host = await new HostBuilder()
            .ConfigureWebHost(web =>
            {
                web.UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddLogging();
                        services.AddRouting();
                        if (redis is not null)
                            services.AddSingleton(redis);
                        services.AddGatewayRateLimiting(new ConfigurationBuilder()
                            .AddInMemoryCollection(settings)
                            .Build());
                    })
                    .Configure(app =>
                    {
                        app.UseRouting();
                        app.UseGatewayRateLimiting();
                        app.UseEndpoints(endpoints =>
                        {
                            endpoints.MapGet("/api/v1/media/preview", () => Results.Ok());
                            endpoints.MapPost("/api/v1/auth/login", () => Results.Ok());
                            if (mapPolicyEndpoint)
                            {
                                endpoints.MapPost("/api/v1/auth/policy-login", () => Results.Ok())
                                    .RequireRateLimiting("auth");
                            }
                        });
                    });
            })
            .StartAsync();

        return host;
    }
}
