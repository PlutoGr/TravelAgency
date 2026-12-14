using System.Net;
using Grpc.Core;
using Grpc.Net.Client;
using TravelAgency.Contracts.Grpc.Identity;

namespace TravelAgency.Identity.IntegrationTests.Grpc;

public sealed class IdentityGrpcKestrelTests : IClassFixture<IdentityGrpcKestrelFixture>
{
    private const string MethodPath = "/identity.IdentityGrpc/GetUserSummary";

    private readonly IdentityGrpcKestrelFixture _fixture;

    public IdentityGrpcKestrelTests(IdentityGrpcKestrelFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task RestPort_ServesHttp1Health()
    {
        using var http = new HttpClient();
        var live = await http.GetAsync($"{_fixture.Address}/health/live");

        live.StatusCode.Should().Be(HttpStatusCode.OK);
        live.Version.Should().Be(HttpVersion.Version11);
    }

    [Fact]
    public async Task Grpc_OnRestPort_IsRefused()
    {
        new Uri(_fixture.Address).Host.Should().Be(new Uri(_fixture.GrpcAddress).Host);

        using var liveChannel = GrpcChannel.ForAddress(_fixture.GrpcAddress);
        var liveClient = new IdentityGrpc.IdentityGrpcClient(liveChannel);
        var summary = await liveClient.GetUserSummaryAsync(
            new GetUserSummaryRequest { UserId = Guid.NewGuid().ToString() },
            new Metadata { { "x-internal-auth", IdentityGrpcKestrelFixture.ServiceToken } });
        summary.Email.Should().Be("grpc-live@test.com");

        using var channel = GrpcChannel.ForAddress(_fixture.Address);
        var client = new IdentityGrpc.IdentityGrpcClient(channel);
        var call = client.GetUserSummaryAsync(new GetUserSummaryRequest { UserId = "x" });

        var ex = await Assert.ThrowsAsync<RpcException>(async () => await call.ResponseAsync);
        ex.StatusCode.Should().BeOneOf(StatusCode.Unavailable, StatusCode.Internal);
    }

    [Fact]
    public async Task Rest_OnGrpcPort_IsNotServed()
    {
        using var handler = new SocketsHttpHandler { EnableMultipleHttp2Connections = true };
        using var http = new HttpClient(handler);
        var request = new HttpRequestMessage(HttpMethod.Get, $"{_fixture.GrpcAddress}/health/live")
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact
        };

        var response = await http.SendAsync(request);

        response.Version.Should().Be(HttpVersion.Version20);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetUserSummary_WithoutToken_ReturnsGrpcStatus16()
    {
        var (status, version) = await GrpcPortProbe.PostAsync($"{_fixture.GrpcAddress}{MethodPath}");

        version.Should().Be(HttpVersion.Version20);
        status.Should().Be("16");
    }

    [Fact]
    public async Task GetUserSummary_WithServiceToken_DoesNotReturnGrpcStatus16()
    {
        var (status, version) = await GrpcPortProbe.PostAsync(
            $"{_fixture.GrpcAddress}{MethodPath}",
            IdentityGrpcKestrelFixture.ServiceToken);

        version.Should().Be(HttpVersion.Version20);
        status.Should().NotBe("16");
        status.Should().Be("3");
    }

    [Fact]
    public async Task GetUserPhone_MatchesStoredPhone_AndLeavesSummaryWithoutPhone()
    {
        using var channel = GrpcChannel.ForAddress(_fixture.GrpcAddress);
        var client = new IdentityGrpc.IdentityGrpcClient(channel);
        var headers = new Metadata { { "x-internal-auth", IdentityGrpcKestrelFixture.ServiceToken } };

        var stored = await client.GetUserPhoneAsync(
            new GetUserPhoneRequest { UserId = Guid.NewGuid().ToString() },
            headers);
        stored.Phone.Should().Be("+79991234567");
        stored.UserId.Should().NotBeNullOrWhiteSpace();

        var empty = await client.GetUserPhoneAsync(
            new GetUserPhoneRequest { UserId = IdentityGrpcKestrelFixture.EmptyPhoneId.ToString() },
            headers);
        empty.Phone.Should().BeEmpty();

        var missing = client.GetUserPhoneAsync(
            new GetUserPhoneRequest { UserId = IdentityGrpcKestrelFixture.MissingId.ToString() },
            headers);
        var notFound = await Assert.ThrowsAsync<RpcException>(async () => await missing.ResponseAsync);
        notFound.StatusCode.Should().Be(StatusCode.NotFound);

        var anonymous = client.GetUserPhoneAsync(new GetUserPhoneRequest { UserId = Guid.NewGuid().ToString() });
        var denied = await Assert.ThrowsAsync<RpcException>(async () => await anonymous.ResponseAsync);
        denied.StatusCode.Should().Be(StatusCode.Unauthenticated);

        var summary = await client.GetUserSummaryAsync(
            new GetUserSummaryRequest { UserId = Guid.NewGuid().ToString() },
            headers);
        summary.Email.Should().Be("grpc-live@test.com");
        summary.DisplayName.Should().Be("Live Probe");
        summary.ToString().Should().NotContain("+79991234567");
        summary.ToString().Should().NotContain("phone");

        var (status, version) = await GrpcPortProbe.PostAsync(
            $"{_fixture.GrpcAddress}/identity.IdentityGrpc/GetUserPhone");
        version.Should().Be(HttpVersion.Version20);
        status.Should().Be("16");
    }

    [Fact]
    public async Task Tk3_GetUsersSummary_WithoutTokenAndWithForeignToken_IsUnauthenticated()
    {
        const string path = "/identity.IdentityGrpc/GetUsersSummary";

        var missing = await GrpcPortProbe.PostAsync($"{_fixture.GrpcAddress}{path}");
        missing.Version.Should().Be(HttpVersion.Version20);
        missing.Status.Should().Be("16");

        var foreign = await GrpcPortProbe.PostAsync($"{_fixture.GrpcAddress}{path}", "foreign-token");
        foreign.Version.Should().Be(HttpVersion.Version20);
        foreign.Status.Should().Be("16");
    }
}
