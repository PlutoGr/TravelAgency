using System.Net;
using Grpc.Core;
using Grpc.Net.Client;
using TravelAgency.Contracts.Grpc.Media;
using TravelAgency.Shared.Infrastructure.Hosting;
using TravelAgency.Media.Domain;

namespace TravelAgency.Media.IntegrationTests.Grpc;

public sealed class MediaGrpcKestrelTests : IClassFixture<MediaGrpcKestrelFixture>
{
    private readonly MediaGrpcKestrelFixture _fixture;

    public MediaGrpcKestrelTests(MediaGrpcKestrelFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task RestPort_ServesHttp1Health_AndGrpcPort_ServesHttp2()
    {
        using var http = new HttpClient();
        var live = await http.GetAsync($"{_fixture.Address}/health/live");
        live.StatusCode.Should().Be(HttpStatusCode.OK);
        live.Version.Should().Be(HttpVersion.Version11);

        var file = await _fixture.SeedTourImageAsync();
        var (client, recorder) = CreateClient();

        var response = await client.GetMediaFilesAsync(
            new GetMediaFilesRequest { Ids = { file.Id.ToString() } },
            AuthHeaders());

        recorder.RequestVersion.Should().Be(HttpVersion.Version20);
        recorder.ResponseVersion.Should().Be(HttpVersion.Version20);
        response.Files.Should().ContainSingle();
        response.Files[0].Id.Should().Be(file.Id.ToString());
        response.Files[0].OwnerId.Should().Be(file.OwnerId);
        response.Files[0].ContentType.Should().Be("image/jpeg");
        response.Files[0].Width.Should().Be(2400);
        response.Files[0].Height.Should().Be(1350);
        response.Files[0].IsPublic.Should().BeFalse();
        response.Files[0].Purpose.Should().Be(MediaPurposes.TourImage);
        response.Files[0].AvailableSizes.Should().Equal(
            TourImageSizes.W200, TourImageSizes.W800, TourImageSizes.W1600);
    }

    [Fact]
    public async Task MarkMediaFilesPublic_IsIdempotent_AndNeverRequiredToHide()
    {
        var file = await _fixture.SeedTourImageAsync();
        var (client, _) = CreateClient();
        var request = new MarkMediaFilesPublicRequest { Ids = { file.Id.ToString(), "not-a-guid" } };

        await client.MarkMediaFilesPublicAsync(request, AuthHeaders());
        await client.MarkMediaFilesPublicAsync(request, AuthHeaders());

        var listed = await client.GetMediaFilesAsync(
            new GetMediaFilesRequest { Ids = { file.Id.ToString(), Guid.NewGuid().ToString() } },
            AuthHeaders());

        listed.Files.Should().ContainSingle();
        listed.Files[0].IsPublic.Should().BeTrue();
        listed.Files[0].Purpose.Should().Be(MediaPurposes.TourImage);
    }

    [Fact]
    public async Task MarkMediaFilesPublic_LeavesOtherPurposesPrivate()
    {
        var general = await _fixture.SeedFileAsync(MediaPurposes.General);
        var (client, _) = CreateClient();

        await client.MarkMediaFilesPublicAsync(
            new MarkMediaFilesPublicRequest { Ids = { general.Id.ToString() } },
            AuthHeaders());

        var listed = await client.GetMediaFilesAsync(
            new GetMediaFilesRequest { Ids = { general.Id.ToString() } },
            AuthHeaders());

        listed.Files.Should().ContainSingle();
        listed.Files[0].Purpose.Should().Be(MediaPurposes.General);
        listed.Files[0].IsPublic.Should().BeFalse();
    }

    [Fact]
    public async Task Tk23_GetMediaFiles_ReturnsScanStatusAndChatClient_WithoutChangingOldFields()
    {
        var ownerId = Guid.NewGuid();
        var chatClientId = Guid.NewGuid();
        var file = await _fixture.SeedChatAttachmentAsync(ownerId, chatClientId);
        var tour = await _fixture.SeedTourImageAsync(ownerId.ToString());
        var (client, _) = CreateClient();

        var response = await client.GetMediaFilesAsync(
            new GetMediaFilesRequest { Ids = { file.Id.ToString(), tour.Id.ToString() } },
            AuthHeaders());

        response.Files.Should().HaveCount(2);
        var attachment = response.Files.Single(item => item.Id == file.Id.ToString());
        attachment.Purpose.Should().Be(MediaPurposes.ChatAttachment);
        attachment.ScanStatus.Should().Be(ScanStatuses.Pending);
        attachment.ChatClientId.Should().Be(chatClientId.ToString());
        attachment.OwnerId.Should().Be(ownerId.ToString());
        attachment.ContentType.Should().Be("application/pdf");
        attachment.OriginalFileName.Should().Be("отчёт.pdf");
        attachment.SizeBytes.Should().Be(4096);
        attachment.IsPublic.Should().BeFalse();

        var image = response.Files.Single(item => item.Id == tour.Id.ToString());
        image.Purpose.Should().Be(MediaPurposes.TourImage);
        image.ScanStatus.Should().BeEmpty();
        image.ChatClientId.Should().BeEmpty();
        image.Width.Should().Be(2400);
        image.Height.Should().Be(1350);
        image.AvailableSizes.Should().Equal(TourImageSizes.W200, TourImageSizes.W800, TourImageSizes.W1600);
    }

    [Fact]
    public async Task Grpc_OnRestPort_IsRefused()
    {
        new Uri(_fixture.Address).Host.Should().Be(new Uri(_fixture.GrpcAddress).Host);

        var (liveClient, _) = CreateClient();
        var listed = await liveClient.GetMediaFilesAsync(
            new GetMediaFilesRequest { Ids = { Guid.NewGuid().ToString() } },
            AuthHeaders());
        listed.Files.Should().BeEmpty();

        var (client, _) = CreateClient(_fixture.Address);
        var call = client.GetMediaFilesAsync(
            new GetMediaFilesRequest { Ids = { Guid.NewGuid().ToString() } },
            AuthHeaders());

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
    public async Task BindChatAttachments_MarksActiveChatFile()
    {
        var ownerId = Guid.NewGuid();
        var chatClientId = Guid.NewGuid();
        var file = await _fixture.SeedChatAttachmentAsync(ownerId, chatClientId);
        var tour = await _fixture.SeedTourImageAsync(ownerId.ToString());
        var (client, _) = CreateClient();

        var mixed = await client.BindChatAttachmentsAsync(
            new BindChatAttachmentsRequest { Ids = { file.Id.ToString(), tour.Id.ToString() } },
            AuthHeaders());
        mixed.Ids.Should().BeEmpty();
        (await _fixture.LoadAsync(file.Id)).ChatAttached.Should().BeFalse();

        var response = await client.BindChatAttachmentsAsync(
            new BindChatAttachmentsRequest { Ids = { file.Id.ToString() } },
            AuthHeaders());

        response.Ids.Should().Equal(file.Id.ToString());
        var stored = await _fixture.LoadAsync(file.Id);
        stored.ChatAttached.Should().BeTrue();
        (await _fixture.LoadAsync(tour.Id)).ChatAttached.Should().BeFalse();
    }

    [Fact]
    public async Task GetMediaFiles_WithoutToken_IsUnauthenticated()
    {
        var (client, _) = CreateClient();
        var call = client.GetMediaFilesAsync(new GetMediaFilesRequest { Ids = { Guid.NewGuid().ToString() } });

        var ex = await Assert.ThrowsAsync<RpcException>(async () => await call.ResponseAsync);
        ex.StatusCode.Should().Be(StatusCode.Unauthenticated);
    }

    [Fact]
    public async Task MarkMediaFilesPublic_WithWrongToken_IsUnauthenticated()
    {
        var (client, _) = CreateClient();
        var headers = new Metadata { { "x-internal-auth", "wrong-token" } };
        var call = client.MarkMediaFilesPublicAsync(new MarkMediaFilesPublicRequest(), headers);

        var ex = await Assert.ThrowsAsync<RpcException>(async () => await call.ResponseAsync);
        ex.StatusCode.Should().Be(StatusCode.Unauthenticated);
    }

    private (MediaService.MediaServiceClient Client, VersionRecordingHandler Recorder) CreateClient(string? address = null)
    {
        var recorder = new VersionRecordingHandler();
        var channel = GrpcChannel.ForAddress(address ?? _fixture.GrpcAddress, new GrpcChannelOptions
        {
            HttpHandler = recorder
        });
        return (new MediaService.MediaServiceClient(channel), recorder);
    }

    private static Metadata AuthHeaders() =>
        new() { { "x-internal-auth", MediaGrpcKestrelFixture.ServiceToken } };

    private sealed class VersionRecordingHandler : DelegatingHandler
    {
        public Version? RequestVersion { get; private set; }
        public Version? ResponseVersion { get; private set; }

        public VersionRecordingHandler()
            : base(new SocketsHttpHandler { EnableMultipleHttp2Connections = true })
        {
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestVersion = request.Version;
            var response = await base.SendAsync(request, cancellationToken);
            ResponseVersion = response.Version;
            return response;
        }
    }
}
