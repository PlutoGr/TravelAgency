using System.Globalization;
using FluentAssertions;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Infrastructure.GrpcClients;
using TravelAgency.Contracts.Grpc.Identity;
using TravelAgency.Shared.Contracts.Authorization;
using TravelAgency.Shared.Infrastructure.GrpcServices;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Grpc;

public class IdentityGrpcClientBatchTests
{
    [Fact]
    public async Task Exactly100Ids_SendsOneCallAndReturnsEveryName()
    {
        var ids = Ids(100);
        await using var identity = await IdentitySummaryDouble.StartAsync(Names(ids));

        var lookup = await identity.Client.GetUsersAsync(ids);

        identity.Calls.Should().ContainSingle()
            .Which.Should().Equal(Texts(ids));
        identity.CallsOverlapped.Should().BeFalse();
        AssertFound(lookup, ids);
    }

    [Fact]
    public async Task OneHundredOneAndTwoHundredFiftyIds_AreSplitAndUnknownsStayNotFound()
    {
        await AssertSplit(101, [100, 1]);
        await AssertSplit(250, [100, 100, 50]);
    }

    [Fact]
    public async Task DuplicatesAreRemovedBeforeBatching_SoFiftyDistinctIdsSendOneCall()
    {
        var distinct = Ids(50);
        var input = distinct.Concat(distinct).Concat(distinct).ToArray();
        input.Should().HaveCount(150);
        await using var identity = await IdentitySummaryDouble.StartAsync(Names(distinct));

        var lookup = await identity.Client.GetUsersAsync(input);

        identity.Calls.Should().ContainSingle()
            .Which.Should().Equal(Texts(distinct));
        AssertFound(lookup, distinct);
    }

    [Fact]
    public async Task EmptyList_DoesNotCallIdentityAndReturnsEmptyOk()
    {
        await using var identity = await IdentitySummaryDouble.StartAsync(new Dictionary<Guid, string>());

        var lookup = await identity.Client.GetUsersAsync([]);

        identity.Calls.Should().BeEmpty();
        lookup.Status.Should().Be(IdentityBatchStatus.Ok);
        lookup.Users.Should().BeEmpty();
    }

    [Fact]
    public async Task SecondBatchFailure_MakesTheWholeLookupUnavailable()
    {
        var ids = Ids(101);
        await using var identity = await IdentitySummaryDouble.StartAsync(Names(ids), failOnCall: 2);

        var lookup = await identity.Client.GetUsersAsync(ids);

        identity.Calls.Select(call => call.Length).Should().Equal(100, 1);
        identity.CallsOverlapped.Should().BeFalse();
        lookup.Status.Should().Be(IdentityBatchStatus.Unavailable);
        lookup.Users.Should().BeEmpty();
        foreach (var id in ids)
        {
            var user = lookup.Find(id);
            user.Status.Should().Be(IdentityLookupStatus.Unavailable);
            user.DisplayName.Should().BeEmpty();
        }
    }

    private static async Task AssertSplit(int count, int[] batchLengths)
    {
        var rows = Enumerable.Range(1, count).Select(n => (n, id: Id(n))).ToArray();
        var ids = rows.Select(row => row.id).ToArray();
        var names = rows.Where(row => row.n % 10 != 0).ToDictionary(row => row.id, row => Name(row.n));
        var unknown = rows.Where(row => row.n % 10 == 0).Select(row => row.id).ToArray();
        await using var identity = await IdentitySummaryDouble.StartAsync(names);

        var lookup = await identity.Client.GetUsersAsync(ids);

        identity.Calls.Select(call => call.Length).Should().Equal(batchLengths);
        identity.Calls.SelectMany(call => call).Should().Equal(Texts(ids));
        identity.Calls.SelectMany(call => call).Should().OnlyHaveUniqueItems();
        identity.CallsOverlapped.Should().BeFalse();
        lookup.Status.Should().Be(IdentityBatchStatus.Ok);
        lookup.Users.Select(user => user.UserId).Should().BeEquivalentTo(names.Keys);
        foreach (var (id, name) in names)
        {
            var found = lookup.Find(id);
            found.Status.Should().Be(IdentityLookupStatus.Found);
            found.DisplayName.Should().Be(name);
        }

        foreach (var id in unknown)
            lookup.Find(id).Status.Should().Be(IdentityLookupStatus.NotFound);
    }

    private static void AssertFound(IdentityUsersLookup lookup, IReadOnlyList<Guid> ids)
    {
        lookup.Status.Should().Be(IdentityBatchStatus.Ok);
        lookup.Users.Should().HaveCount(ids.Count);
        foreach (var id in ids)
        {
            var found = lookup.Find(id);
            found.Status.Should().Be(IdentityLookupStatus.Found);
            found.DisplayName.Should().Be(Name(Number(id)));
        }
    }

    private static Guid[] Ids(int count) => Enumerable.Range(1, count).Select(Id).ToArray();

    private static Dictionary<Guid, string> Names(IEnumerable<Guid> ids) =>
        ids.ToDictionary(id => id, id => Name(Number(id)));

    private static IEnumerable<string> Texts(IEnumerable<Guid> ids) => ids.Select(id => id.ToString());

    private static string Name(int n) => "Имя " + n.ToString("D3", CultureInfo.InvariantCulture);

    private static int Number(Guid id) =>
        int.Parse(id.ToString("N")[^12..], CultureInfo.InvariantCulture);

    internal static Guid Id(int n) => Guid.Parse($"00000000-0000-4000-8000-{n.ToString("D12", CultureInfo.InvariantCulture)}");
}

/// <summary>Подмена Identity: считает вызовы GetUsersSummary и отклоняет пакет длиннее 100.</summary>
internal sealed class IdentitySummaryDouble : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly GrpcChannel _channel;
    private readonly Plan _plan;

    private IdentitySummaryDouble(IHost host, GrpcChannel channel, Plan plan, IdentityGrpcClient client)
    {
        _host = host;
        _channel = channel;
        _plan = plan;
        Client = client;
    }

    public IdentityGrpcClient Client { get; }

    public IReadOnlyList<string[]> Calls => _plan.Calls;

    public bool CallsOverlapped => _plan.Overlapped;

    public static async Task<IdentitySummaryDouble> StartAsync(
        IReadOnlyDictionary<Guid, string> names,
        int? failOnCall = null)
    {
        var plan = new Plan(names, failOnCall);
        var host = Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(web =>
            {
                web.UseTestServer();
                web.ConfigureServices(services =>
                {
                    services.AddGrpc();
                    services.AddSingleton(plan);
                });
                web.Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(endpoints => endpoints.MapGrpcService<SummaryService>());
                });
            })
            .Build();
        await host.StartAsync();

        var server = host.GetTestServer();
        var httpClient = server.CreateClient();
        var channel = GrpcChannel.ForAddress(httpClient.BaseAddress!, new GrpcChannelOptions
        {
            HttpClient = httpClient,
            DisposeHttpClient = true
        });
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GrpcSettings:InternalServiceToken"] = "test-token"
            })
            .Build();
        var client = new IdentityGrpcClient(
            new IdentityGrpc.IdentityGrpcClient(channel),
            new GrpcAuthCallOptionsFactory(configuration),
            NullLogger<IdentityGrpcClient>.Instance);
        return new IdentitySummaryDouble(host, channel, plan, client);
    }

    public async ValueTask DisposeAsync()
    {
        _channel.Dispose();
        await _host.StopAsync();
        _host.Dispose();
    }

    private sealed class Plan(IReadOnlyDictionary<Guid, string> names, int? failOnCall)
    {
        private int _active;

        public IReadOnlyDictionary<Guid, string> Names { get; } = names;

        public int? FailOnCall { get; } = failOnCall;

        public List<string[]> Calls { get; } = [];

        public bool Overlapped { get; private set; }

        public void Enter()
        {
            if (Interlocked.Increment(ref _active) > 1)
                Overlapped = true;
        }

        public void Exit() => Interlocked.Decrement(ref _active);
    }

    private sealed class SummaryService(Plan plan) : IdentityGrpc.IdentityGrpcBase
    {
        public override Task<GetUsersSummaryResponse> GetUsersSummary(
            GetUsersSummaryRequest request,
            ServerCallContext context)
        {
            plan.Enter();
            try
            {
                plan.Calls.Add(request.UserIds.ToArray());
                if (request.UserIds.Count > 100)
                    throw new RpcException(new Status(StatusCode.InvalidArgument, "At most 100 user ids."));

                if (plan.FailOnCall == plan.Calls.Count)
                    throw new RpcException(new Status(StatusCode.Unavailable, "batch failed"));

                var response = new GetUsersSummaryResponse();
                foreach (var raw in request.UserIds)
                {
                    if (!Guid.TryParse(raw, out var userId) || !plan.Names.TryGetValue(userId, out var name))
                        continue;

                    response.Users.Add(new UserSummaryResponse
                    {
                        UserId = userId.ToString(),
                        DisplayName = name,
                        Role = AppRoles.Client
                    });
                }

                return Task.FromResult(response);
            }
            finally
            {
                plan.Exit();
            }
        }
    }
}
