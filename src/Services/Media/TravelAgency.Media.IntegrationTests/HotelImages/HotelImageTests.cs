using System.Net.Http.Headers;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;
using TravelAgency.Contracts.Grpc.Media;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Media.Infrastructure.Persistence;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Media.IntegrationTests.HotelImages;

public sealed class HotelImageTests : IClassFixture<HotelImageFixture>
{
    private const string Source = "https://commons.wikimedia.org/wiki/File:Example.jpg";
    private const string LicenseCc0 = "CC0 1.0";
    private const string LicenseCcBy = "CC BY 4.0";
    private const string Attribution = "Автор Примера, CC BY 4.0";

    private readonly HotelImageFixture _fixture;

    public HotelImageTests(HotelImageFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Tk13_UploadJpeg_ReturnsId_AndStoresHotelImage()
    {
        var id = await UploadAsync(HotelImageBytes.Jpeg(seed: 13), "image/jpeg", "sea.jpg");
        var info = await GetInfoAsync(id);
        info.Purpose.Should().Be(MediaPurposes.HotelImage);
        info.Purpose.Should().NotBe(MediaPurposes.TourImage);
        Guid.Parse(id).Should().NotBe(Guid.Empty);
    }

    [Fact]
    public async Task Tk14_UploadPngWebpGif_AreAccepted()
    {
        var png = await UploadAsync(HotelImageBytes.Png(seed: 14), "image/png", "room.png");
        var webp = await UploadAsync(HotelImageBytes.Webp(seed: 15), "image/webp", "room.webp");
        var gif = await UploadAsync(HotelImageBytes.Gif(seed: 16), "image/gif", "room.gif");

        foreach (var id in new[] { png, webp, gif })
        {
            var info = await GetInfoAsync(id);
            info.Purpose.Should().Be(MediaPurposes.HotelImage);
        }
    }

    [Fact]
    public async Task Tk15_JpegOfExactlyTenMegabytes_IsAccepted()
    {
        var bytes = HotelImageBytes.JpegOfExactSize(HotelImageBytes.MediaMaxBytes, seed: 17);
        bytes.Length.Should().Be(10_485_760);
        var id = await UploadAsync(bytes, "image/jpeg", "limit.jpg");
        (await GetInfoAsync(id)).Purpose.Should().Be(MediaPurposes.HotelImage);
    }

    [Fact]
    public async Task Tk16_FileLargerThanTenMegabytes_IsRejected_WithoutPublicFile()
    {
        var beforeFiles = await _fixture.CountMediaFilesAsync();
        var beforeObjects = await _fixture.CountStoredObjectsAsync();
        var bytes = HotelImageBytes.JpegOfExactSize(HotelImageBytes.MediaMaxBytes + 1, seed: 18);

        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            UploadAsync(bytes, "image/jpeg", "too-big.jpg"));
        ex.StatusCode.Should().BeOneOf(StatusCode.InvalidArgument, StatusCode.OutOfRange, StatusCode.ResourceExhausted);

        (await _fixture.CountMediaFilesAsync()).Should().Be(beforeFiles);
        (await _fixture.CountStoredObjectsAsync()).Should().Be(beforeObjects);
    }

    [Fact]
    public async Task Tk17_EmptyBody_IsRejected()
    {
        var before = await _fixture.CountMediaFilesAsync();
        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            UploadAsync([], "image/jpeg", "empty.jpg"));
        ex.StatusCode.Should().Be(StatusCode.InvalidArgument);
        (await _fixture.CountMediaFilesAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk18_CorruptJpeg_IsRejected()
    {
        var before = await _fixture.CountMediaFilesAsync();
        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            UploadAsync(HotelImageBytes.CorruptJpeg(), "image/jpeg", "broken.jpg"));
        ex.StatusCode.Should().Be(StatusCode.InvalidArgument);
        (await _fixture.CountMediaFilesAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk19_PngDeclaredAsJpeg_IsRejected()
    {
        var before = await _fixture.CountMediaFilesAsync();
        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            UploadAsync(HotelImageBytes.Png(seed: 19), "image/jpeg", "mismatch.jpg"));
        ex.StatusCode.Should().Be(StatusCode.InvalidArgument);
        (await _fixture.CountMediaFilesAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk20_Pdf_IsRejected()
    {
        var before = await _fixture.CountMediaFilesAsync();
        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            UploadAsync(HotelImageBytes.Pdf(), "application/pdf", "doc.pdf"));
        ex.StatusCode.Should().Be(StatusCode.InvalidArgument);
        (await _fixture.CountMediaFilesAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk21_MissingInternalAuth_IsUnauthenticated_AndStoresNothing()
    {
        var before = await _fixture.CountMediaFilesAsync();
        var client = CreateClient();
        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            UploadWithoutAuthAsync(client, HotelImageBytes.Jpeg(seed: 21), "image/jpeg", "no-auth.jpg"));
        ex.StatusCode.Should().Be(StatusCode.Unauthenticated);
        (await _fixture.CountMediaFilesAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk22_WrongInternalAuth_IsUnauthenticated_AndStoresNothing()
    {
        var before = await _fixture.CountMediaFilesAsync();
        var client = CreateClient();
        var headers = new Metadata { { "x-internal-auth", "wrong-token" } };
        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            UploadAsync(HotelImageBytes.Jpeg(seed: 22), "image/jpeg", "bad-auth.jpg", client, headers));
        ex.StatusCode.Should().Be(StatusCode.Unauthenticated);
        (await _fixture.CountMediaFilesAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk23_HttpUploadHotelImage_DoesNotCreatePublicHotelPhoto()
    {
        using var http = Http();
        foreach (var token in new string?[] { null, JwtTokenHelper.GenerateToken(role: AppRoles.Client), JwtTokenHelper.GenerateToken(role: AppRoles.Manager) })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/media/upload?purpose=hotel-image");
            if (token is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var content = new MultipartFormDataContent();
            var file = new ByteArrayContent(HotelImageBytes.Jpeg(seed: 23));
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            content.Add(file, "file", "hotel.jpg");
            request.Content = content;
            var response = await http.SendAsync(request);
            response.IsSuccessStatusCode.Should().BeFalse();
        }
    }

    [Fact]
    public async Task Tk24_InterruptedUpload_LeavesNoPublicFile_AndRetrySucceeds()
    {
        var bytes = HotelImageBytes.Jpeg(seed: 24);
        var client = CreateClient();
        using var call = client.UploadHotelImage(AuthHeaders());
        await call.RequestStream.WriteAsync(HeaderMessage("cut.jpg", "image/jpeg"));
        await call.RequestStream.WriteAsync(new UploadHotelImageRequest
        {
            Chunk = ByteString.CopyFrom(bytes.AsSpan(0, Math.Min(32, bytes.Length)))
        });

        var interrupted = await Assert.ThrowsAsync<RpcException>(async () =>
        {
            await call.RequestStream.CompleteAsync();
            await call.ResponseAsync;
        });
        interrupted.StatusCode.Should().NotBe(StatusCode.OK);

        var id = await UploadAsync(bytes, "image/jpeg", "cut.jpg");
        var publicFile = await Http().GetAsync($"/media/files/{id}/w800");
        publicFile.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk26_HotelImage_IsPublicImmediately()
    {
        var id = await UploadAsync(HotelImageBytes.Jpeg(seed: 26), "image/jpeg", "public.jpg");
        var response = await Http().GetAsync($"/media/files/{id}/w800");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await AssertImageAsync(response);
    }

    [Fact]
    public async Task Tk27_EveryListedSize_ServesImage_IncludingOriginalAndPreviews()
    {
        var id = await UploadAsync(HotelImageBytes.Jpeg(900, 500, 27), "image/jpeg", "sizes.jpg");
        var info = await GetInfoAsync(id);
        info.AvailableSizes.Should().Contain("original");
        info.AvailableSizes.Should().Contain(TourImageSizes.W200);
        info.AvailableSizes.Should().Contain(TourImageSizes.W800);
        info.AvailableSizes.Should().Contain(TourImageSizes.W1600);

        foreach (var size in info.AvailableSizes)
        {
            var response = await Http().GetAsync($"/media/files/{id}/{size}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            await AssertImageAsync(response);
        }
    }

    [Fact]
    public async Task Tk28_UnknownIdOrSize_Is404()
    {
        var id = await UploadAsync(HotelImageBytes.Jpeg(seed: 28), "image/jpeg", "known.jpg");
        (await Http().GetAsync($"/media/files/{Guid.NewGuid()}/w800")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Http().GetAsync($"/media/files/{id}/w999")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tk29_PublicResponse_DoesNotRevealMinioOrSource()
    {
        var id = await UploadAsync(HotelImageBytes.Jpeg(seed: 29), "image/jpeg", "own.jpg");
        foreach (var size in new[] { "original", "w800" })
        {
            var response = await Http().GetAsync($"/media/files/{id}/{size}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Headers.Location.Should().BeNull();
            var headers = string.Join('\n', response.Headers
                .Where(h => !h.Key.Equals("X-Correlation-Id", StringComparison.OrdinalIgnoreCase))
                .Select(h => h.Key + ":" + string.Join(',', h.Value)));
            headers.Should().NotContain("minio");
            headers.Should().NotContain("wikimedia");
            headers.Should().NotContain("9000");
            var body = await response.Content.ReadAsByteArrayAsync();
            var text = System.Text.Encoding.Latin1.GetString(body);
            text.Should().NotContain("minio");
            text.Should().NotContain("wikimedia.org");
        }
    }

    [Fact]
    public async Task Tk31_MarkMediaFilesPublic_DoesNotChangeHotelImageOrGeneral()
    {
        var hotelId = await UploadAsync(HotelImageBytes.Jpeg(seed: 31), "image/jpeg", "hotel.jpg");
        var general = await SeedPrivateAsync(MediaPurposes.General);
        var client = CreateClient();
        await client.MarkMediaFilesPublicAsync(
            new MarkMediaFilesPublicRequest { Ids = { hotelId, general.Id.ToString() } },
            AuthHeaders());

        (await Http().GetAsync($"/media/files/{hotelId}/w800")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetInfoAsync(general.Id.ToString())).IsPublic.Should().BeFalse();
        (await Http().GetAsync($"/media/files/{general.Id}/w800")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tk32_RepeatedUpload_ReusesSameId()
    {
        var bytes = HotelImageBytes.Jpeg(seed: 32);
        var first = await UploadAsync(bytes, "image/jpeg", "same.jpg");
        var second = await UploadAsync(bytes, "image/jpeg", "same.jpg");
        second.Should().Be(first);
        (await CountHotelImagesWithHashAsync(bytes)).Should().Be(1);
    }

    [Fact]
    public async Task Tk33_ConcurrentUploads_ReturnSameId_WithoutServerError()
    {
        var bytes = HotelImageBytes.Jpeg(seed: 33);
        var first = UploadAsync(bytes, "image/jpeg", "race.jpg");
        var second = UploadAsync(bytes, "image/jpeg", "race.jpg");
        var ids = await Task.WhenAll(first, second);
        ids[0].Should().Be(ids[1]);
        (await CountHotelImagesWithHashAsync(bytes)).Should().Be(1);
        (await Http().GetAsync($"/media/files/{ids[0]}/w800")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk34_Dedup_DoesNotPublishPrivateFileOfAnotherPurpose()
    {
        var bytes = HotelImageBytes.Jpeg(seed: 34);
        var privateFile = await SeedPrivateAsync(MediaPurposes.General, bytes);
        var hotelId = await UploadAsync(bytes, "image/jpeg", "hotel.jpg");
        hotelId.Should().NotBe(privateFile.Id.ToString());

        (await Http().GetAsync($"/media/files/{privateFile.Id}/w800")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await GetInfoAsync(privateFile.Id.ToString())).IsPublic.Should().BeFalse();
        (await Http().GetAsync($"/media/files/{hotelId}/w800")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk35_RepeatedUpload_KeepsOriginalLicenseMetadata()
    {
        var bytes = HotelImageBytes.Jpeg(seed: 35);
        var id = await UploadAsync(bytes, "image/jpeg", "keep.jpg", source: Source, license: LicenseCcBy, attribution: Attribution);
        var again = await UploadAsync(
            bytes,
            "image/jpeg",
            "keep.jpg",
            source: "https://example.com/other",
            license: LicenseCc0,
            attribution: "Другой автор");
        again.Should().Be(id);
        var info = await GetInfoAsync(id);
        info.Source.Should().Be(Source);
        info.License.Should().Be(LicenseCcBy);
        info.Attribution.Should().Be(Attribution);
    }

    [Fact]
    public async Task Tk36_GetMediaFiles_ReturnsHotelLicenseMetadata()
    {
        var id = await UploadAsync(
            HotelImageBytes.Jpeg(seed: 36),
            "image/jpeg",
            "meta.jpg",
            source: Source,
            license: LicenseCcBy,
            attribution: Attribution);
        var info = await GetInfoAsync(id);
        info.Purpose.Should().Be(MediaPurposes.HotelImage);
        info.Source.Should().Be(Source);
        info.License.Should().Be(LicenseCcBy);
        info.Attribution.Should().Be(Attribution);
    }

    [Fact]
    public async Task Tk37_ExifDoesNotDropStoredLicenseMetadata()
    {
        var id = await UploadAsync(
            HotelImageBytes.JpegWithExif(37),
            "image/jpeg",
            "exif.jpg",
            source: Source,
            license: LicenseCcBy,
            attribution: Attribution);
        var info = await GetInfoAsync(id);
        info.Source.Should().Be(Source);
        info.License.Should().Be(LicenseCcBy);
        info.Attribution.Should().Be(Attribution);
        await AssertImageAsync(await Http().GetAsync($"/media/files/{id}/original"));
        await AssertImageAsync(await Http().GetAsync($"/media/files/{id}/w200"));
    }

    [Fact]
    public async Task Tk38_GetMediaFiles_WithoutAuth_DoesNotReturnLicense()
    {
        var id = await UploadAsync(HotelImageBytes.Jpeg(seed: 38), "image/jpeg", "secret.jpg");
        var client = CreateClient();
        var missing = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.GetMediaFilesAsync(new GetMediaFilesRequest { Ids = { id } }));
        missing.StatusCode.Should().Be(StatusCode.Unauthenticated);

        var wrong = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.GetMediaFilesAsync(
                new GetMediaFilesRequest { Ids = { id } },
                new Metadata { { "x-internal-auth", "wrong-token" } }));
        wrong.StatusCode.Should().Be(StatusCode.Unauthenticated);
    }

    [Fact]
    public async Task Tk41_TourImageGif_IsStillRejected()
    {
        using var http = Http();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/media/upload?purpose=tour-image");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", JwtTokenHelper.GenerateToken(role: AppRoles.Manager));
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(HotelImageBytes.Gif(seed: 41));
        file.Headers.ContentType = new MediaTypeHeaderValue("image/gif");
        content.Add(file, "file", "tour.gif");
        request.Content = content;
        var response = await http.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk42_PublishedTourImage_RemainsPublic()
    {
        var tour = await SeedPrivateAsync(MediaPurposes.TourImage, HotelImageBytes.Jpeg(seed: 42), markPublic: true, withTourPreviews: true);
        var response = await Http().GetAsync($"/media/files/{tour.Id}/w800");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl?.ToString().Should().Be("public, max-age=31536000, immutable");
    }

    [Fact]
    public async Task Tk43_TwoDifferentJpegs_GetDifferentIds()
    {
        var first = await UploadAsync(HotelImageBytes.Jpeg(seed: 43), "image/jpeg", "a.jpg");
        var second = await UploadAsync(HotelImageBytes.Jpeg(seed: 44), "image/jpeg", "b.jpg");
        first.Should().NotBe(second);
        (await Http().GetAsync($"/media/files/{first}/w800")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Http().GetAsync($"/media/files/{second}/w800")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk44_GetMediaById_DoesNotTreatHotelImageAsPublicTourImage()
    {
        var id = await UploadAsync(HotelImageBytes.Jpeg(seed: 45), "image/jpeg", "hotel.jpg");
        (await Http().GetAsync($"/media/{id}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/media/{id}");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", JwtTokenHelper.GenerateToken(role: AppRoles.Client));
        (await Http().SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await Http().GetAsync($"/media/files/{id}/w800")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tk47_Restart_KeepsDedupAndLicenseMetadata()
    {
        var bytes = HotelImageBytes.Jpeg(seed: 47);
        var id = await UploadAsync(bytes, "image/jpeg", "persist.jpg", license: LicenseCcBy, attribution: Attribution);
        await _fixture.RestartAppAsync();
        var again = await UploadAsync(bytes, "image/jpeg", "persist.jpg", license: LicenseCcBy, attribution: Attribution);
        again.Should().Be(id);
        var info = await GetInfoAsync(id);
        info.Source.Should().Be(Source);
        info.License.Should().Be(LicenseCcBy);
        info.Attribution.Should().Be(Attribution);
        (await CountHotelImagesWithHashAsync(bytes)).Should().Be(1);
    }

    [Fact]
    public async Task Tk48_UnknownOrUnlistedSize_Is404()
    {
        var id = await UploadAsync(HotelImageBytes.Jpeg(seed: 48), "image/jpeg", "size.jpg");
        (await Http().GetAsync($"/media/files/{id}/feed")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Http().GetAsync($"/media/files/{id}/a256")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(null, LicenseCc0, Attribution)]
    [InlineData(Source, null, Attribution)]
    [InlineData(null, null, Attribution)]
    [InlineData("", LicenseCc0, Attribution)]
    [InlineData(Source, "", Attribution)]
    [InlineData("   ", LicenseCc0, Attribution)]
    [InlineData(Source, "   ", Attribution)]
    public async Task Tk49_MissingSourceOrLicense_IsInvalidArgument(string? source, string? license, string? attribution)
    {
        var beforeFiles = await _fixture.CountMediaFilesAsync();
        var beforeObjects = await _fixture.CountStoredObjectsAsync();
        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            UploadAsync(HotelImageBytes.Jpeg(seed: 49), "image/jpeg", "meta.jpg", source: source, license: license, attribution: attribution));
        ex.StatusCode.Should().Be(StatusCode.InvalidArgument);
        (await _fixture.CountMediaFilesAsync()).Should().Be(beforeFiles);
        (await _fixture.CountStoredObjectsAsync()).Should().Be(beforeObjects);
    }

    [Fact]
    public async Task RejectedUpload_ThatKeepsSendingPastDrainLimit_FinishesWithoutStoring()
    {
        var beforeFiles = await _fixture.CountMediaFilesAsync();
        var beforeObjects = await _fixture.CountStoredObjectsAsync();
        var client = CreateClient();
        using var call = client.UploadHotelImage(AuthHeaders());
        await call.RequestStream.WriteAsync(HeaderMessage("flood.jpg", "image/jpeg", source: "", license: LicenseCc0));

        var chunk = new byte[64 * 1024];
        var sent = 0;
        var limit = 32 * 1024 * 1024;
        RpcException? failure = null;
        try
        {
            while (sent <= limit + chunk.Length)
            {
                await call.RequestStream.WriteAsync(new UploadHotelImageRequest
                {
                    Chunk = ByteString.CopyFrom(chunk)
                });
                sent += chunk.Length;
            }

            await call.RequestStream.CompleteAsync();
            await call.ResponseAsync;
        }
        catch (RpcException ex)
        {
            failure = ex;
        }

        failure.Should().NotBeNull();
        failure!.StatusCode.Should().BeOneOf(StatusCode.Cancelled, StatusCode.ResourceExhausted, StatusCode.InvalidArgument);
        if (sent <= limit)
            failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
        (await _fixture.CountMediaFilesAsync()).Should().Be(beforeFiles);
        (await _fixture.CountStoredObjectsAsync()).Should().Be(beforeObjects);
    }

    [Fact]
    public async Task RejectedUpload_ThatStopsSending_FinishesWithinDrainTimeout_WithoutStoring()
    {
        var beforeFiles = await _fixture.CountMediaFilesAsync();
        var beforeObjects = await _fixture.CountStoredObjectsAsync();
        var client = CreateClient();
        using var call = client.UploadHotelImage(AuthHeaders());
        await call.RequestStream.WriteAsync(HeaderMessage("hang.jpg", "image/jpeg", source: "", license: LicenseCc0));

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var finished = call.ResponseAsync.WaitAsync(deadline.Token);
        var ex = await Assert.ThrowsAsync<RpcException>(() => finished);
        ex.StatusCode.Should().BeOneOf(StatusCode.Cancelled, StatusCode.ResourceExhausted);
        (await _fixture.CountMediaFilesAsync()).Should().Be(beforeFiles);
        (await _fixture.CountStoredObjectsAsync()).Should().Be(beforeObjects);
    }

    [Fact]
    public async Task Tk50_AttributionRequiredOnlyWhenLicenseRequiresIt()
    {
        var cc0 = await UploadAsync(
            HotelImageBytes.Jpeg(seed: 50),
            "image/jpeg",
            "cc0.jpg",
            license: LicenseCc0,
            attribution: "");
        (await GetInfoAsync(cc0)).Attribution.Should().BeNullOrEmpty();

        var missing = await Assert.ThrowsAsync<RpcException>(() =>
            UploadAsync(HotelImageBytes.Jpeg(seed: 51), "image/jpeg", "by.jpg", license: LicenseCcBy, attribution: ""));
        missing.StatusCode.Should().Be(StatusCode.InvalidArgument);

        var spaces = await Assert.ThrowsAsync<RpcException>(() =>
            UploadAsync(HotelImageBytes.Jpeg(seed: 51), "image/jpeg", "by.jpg", license: LicenseCcBy, attribution: "   "));
        spaces.StatusCode.Should().Be(StatusCode.InvalidArgument);

        var saved = await UploadAsync(
            HotelImageBytes.Jpeg(seed: 51),
            "image/jpeg",
            "by.jpg",
            license: LicenseCcBy,
            attribution: Attribution);
        (await GetInfoAsync(saved)).Attribution.Should().Be(Attribution);
    }

    [Fact]
    public async Task Tk51_RepeatWithoutMetadata_IsRejected_AndOldPurposesStayUnchanged()
    {
        var bytes = HotelImageBytes.Jpeg(seed: 52);
        var id = await UploadAsync(bytes, "image/jpeg", "keep.jpg", license: LicenseCcBy, attribution: Attribution);

        var noSource = await Assert.ThrowsAsync<RpcException>(() =>
            UploadAsync(bytes, "image/jpeg", "keep.jpg", source: "", license: LicenseCcBy, attribution: Attribution));
        noSource.StatusCode.Should().Be(StatusCode.InvalidArgument);

        var noLicense = await Assert.ThrowsAsync<RpcException>(() =>
            UploadAsync(bytes, "image/jpeg", "keep.jpg", source: Source, license: "", attribution: Attribution));
        noLicense.StatusCode.Should().Be(StatusCode.InvalidArgument);

        var info = await GetInfoAsync(id);
        info.Source.Should().Be(Source);
        info.License.Should().Be(LicenseCcBy);
        (await Http().GetAsync($"/media/files/{id}/w800")).StatusCode.Should().Be(HttpStatusCode.OK);

        using var http = Http();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/media/upload?purpose=tour-image");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", JwtTokenHelper.GenerateToken(role: AppRoles.Manager));
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(HotelImageBytes.Jpeg(seed: 53));
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        content.Add(file, "file", "tour.jpg");
        request.Content = content;
        var uploaded = await http.SendAsync(request);
        uploaded.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private HttpClient Http() => new() { BaseAddress = new Uri(_fixture.Address) };

    private MediaService.MediaServiceClient CreateClient()
    {
        var channel = GrpcChannel.ForAddress(_fixture.GrpcAddress, new GrpcChannelOptions
        {
            HttpHandler = new SocketsHttpHandler { EnableMultipleHttp2Connections = true }
        });
        return new MediaService.MediaServiceClient(channel);
    }

    private static Metadata AuthHeaders() =>
        new() { { "x-internal-auth", HotelImageFixture.ServiceToken } };

    private static async Task UploadWithoutAuthAsync(
        MediaService.MediaServiceClient client,
        byte[] bytes,
        string contentType,
        string fileName)
    {
        using var call = client.UploadHotelImage();
        await FinishRejectedOrAcceptedUploadAsync(call, bytes, HeaderMessage(fileName, contentType));
    }

    private async Task<string> UploadAsync(
        byte[] bytes,
        string contentType,
        string fileName,
        MediaService.MediaServiceClient? client = null,
        Metadata? headers = default,
        string? source = Source,
        string? license = LicenseCc0,
        string? attribution = "")
    {
        client ??= CreateClient();
        headers ??= AuthHeaders();
        using var call = headers is null
            ? client.UploadHotelImage()
            : client.UploadHotelImage(headers);
        var response = await FinishRejectedOrAcceptedUploadAsync(
            call,
            bytes,
            HeaderMessage(fileName, contentType, source, license, attribution));
        response.Id.Should().NotBeNullOrWhiteSpace();
        return response.Id;
    }

    private static async Task<UploadHotelImageResponse> FinishRejectedOrAcceptedUploadAsync(
        AsyncClientStreamingCall<UploadHotelImageRequest, UploadHotelImageResponse> call,
        byte[] bytes,
        UploadHotelImageRequest header)
    {
        try
        {
            await call.RequestStream.WriteAsync(header);
            const int chunk = 64 * 1024;
            for (var offset = 0; offset < bytes.Length; offset += chunk)
            {
                var length = Math.Min(chunk, bytes.Length - offset);
                await call.RequestStream.WriteAsync(new UploadHotelImageRequest
                {
                    Chunk = ByteString.CopyFrom(bytes, offset, length)
                });
            }

            await call.RequestStream.CompleteAsync();
        }
        catch (RpcException)
        {
            // Сервер мог завершить вызов, пока клиент ещё писал поток: итоговый статус берётся из ответа.
        }

        return await call.ResponseAsync;
    }

    private static UploadHotelImageRequest HeaderMessage(
        string fileName,
        string contentType,
        string? source = Source,
        string? license = LicenseCc0,
        string? attribution = "") =>
        new()
        {
            Header = new UploadHotelImageHeader
            {
                FileName = fileName,
                ContentType = contentType,
                Source = source ?? string.Empty,
                License = license ?? string.Empty,
                Attribution = attribution ?? string.Empty
            }
        };

    private async Task<MediaFileInfo> GetInfoAsync(string id)
    {
        var response = await CreateClient().GetMediaFilesAsync(
            new GetMediaFilesRequest { Ids = { id } },
            AuthHeaders());
        response.Files.Should().ContainSingle();
        return response.Files[0];
    }

    private async Task<MediaFile> SeedPrivateAsync(
        string purpose,
        byte[]? bytes = null,
        bool markPublic = false,
        bool withTourPreviews = false)
    {
        bytes ??= HotelImageBytes.Jpeg(seed: 90);
        await using var scope = _fixture.Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
        var storage = scope.ServiceProvider.GetRequiredService<TravelAgency.Media.Application.Interfaces.IStorageService>();
        var id = Guid.NewGuid();
        var key = $"seed/{id:N}/file.jpg";
        await using (var stream = new MemoryStream(bytes, writable: false))
            await storage.UploadAsync(stream, key, "image/jpeg");

        var file = MediaFile.Create("seed.jpg", "image/jpeg", bytes.Length, key, Guid.NewGuid().ToString(), purpose, 640, 360, id);
        if (withTourPreviews)
        {
            foreach (var size in new[] { TourImageSizes.W200, TourImageSizes.W800, TourImageSizes.W1600 })
            {
                var previewKey = key + "-preview-" + size;
                await using var stream = new MemoryStream(bytes, writable: false);
                await storage.UploadAsync(stream, previewKey, "image/jpeg");
                file.AddThumbnail(previewKey, 200, 100, size);
            }
        }

        if (markPublic)
            file.MarkPublic();
        await repo.AddAsync(file);
        await repo.SaveChangesAsync();
        return file;
    }

    private async Task<int> CountHotelImagesWithHashAsync(byte[] bytes)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        return await db.MediaFiles.CountAsync(f => f.Purpose == MediaPurposes.HotelImage && f.ContentHash == hash);
    }

    private static async Task AssertImageAsync(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.Should().StartWith("image/");
        var body = await response.Content.ReadAsByteArrayAsync();
        body.Should().NotBeEmpty();
        using var image = Image.Load(body);
        image.Width.Should().BeGreaterThan(0);
    }
}
