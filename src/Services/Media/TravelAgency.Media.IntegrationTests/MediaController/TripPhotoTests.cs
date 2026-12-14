using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Media.Infrastructure.Persistence;
using TravelAgency.Media.Infrastructure.Services;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Media.IntegrationTests.MediaController;

public class TripPhotoTests : IClassFixture<CustomWebApplicationFactory>
{
    private const string OwnerId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;
    private readonly ConcurrentDictionary<string, byte[]> _saved = new();

    public TripPhotoTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        var real = new ImageProcessingService();
        _factory.ImageProcessingService
            .GetDimensionsAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(ci => real.GetDimensionsAsync(ci.Arg<Stream>(), ci.Arg<CancellationToken>()));
        _factory.ImageProcessingService
            .CopyWithoutMetadataAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(ci => real.CopyWithoutMetadataAsync(ci.Arg<Stream>(), ci.Arg<CancellationToken>()));
        _factory.ImageProcessingService
            .ResizeWithinAsync(Arg.Any<Stream>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(ci => real.ResizeWithinAsync(ci.Arg<Stream>(), ci.ArgAt<int>(1), ci.Arg<CancellationToken>()));
        _factory.StorageService
            .UploadAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var stream = ci.Arg<Stream>();
                var key = ci.ArgAt<string>(1);
                if (stream.CanSeek)
                    stream.Position = 0;
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                _saved[key] = copy.ToArray();
                if (stream.CanSeek)
                    stream.Position = 0;
                return Task.FromResult(key);
            });
    }

    [Fact]
    public async Task Tk1_TripPhoto_IsPublic_HasPreviews_AndDropsGps()
    {
        var jpeg = await JpegWithGpsAsync();
        AssertHasGps(jpeg);

        var before = await CountFilesAsync();
        var uploaded = await UploadAsync(AppRoles.Manager, OwnerId, "image/jpeg", "trip.jpg", jpeg);
        uploaded.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await uploaded.Content.ReadFromJsonAsync<TravelAgency.Media.Application.Features.Upload.UploadMediaResponse>();
        body.Should().NotBeNull();
        body!.IsPublic.Should().BeTrue();
        (await CountFilesAsync()).Should().Be(before + 1);

        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
        var file = await repo.GetByIdAsync(body.Id);
        file.Should().NotBeNull();
        file!.Purpose.Should().Be(MediaPurposes.TripPhoto);
        file.IsPublic.Should().BeTrue();
        file.Thumbnails.Select(thumb => thumb.SizeCode).Should().BeEquivalentTo(
            TourImageSizes.W200, TourImageSizes.W800, TourImageSizes.W1600);

        _saved.Should().NotBeEmpty();
        foreach (var bytes in _saved.Values)
            AssertNoGps(bytes);

        var preview = await _client.GetAsync($"/media/files/{body.Id}/w800");
        preview.StatusCode.Should().Be(HttpStatusCode.OK);
        preview.Content.Headers.ContentType?.MediaType.Should().StartWith("image/");
    }

    [Fact]
    public async Task Tk2_Client_CannotUploadTripPhoto()
    {
        var before = await CountFilesAsync();
        var jpeg = await JpegWithGpsAsync();
        var response = await UploadAsync(AppRoles.Client, OwnerId, "image/jpeg", "trip.jpg", jpeg);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountFilesAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk3_RejectsGifPdfOversizedPngMislabeledTextAndUnreadableJpeg()
    {
        var before = await CountFilesAsync();
        var cases = new (string Type, string Name, byte[] Bytes, string Text)[]
        {
            ("image/gif", "anim.gif", [0x47, 0x49, 0x46, 0x38, 0x39, 0x61], "Подходят JPG"),
            ("application/pdf", "note.pdf", [0x25, 0x50, 0x44, 0x46, 0x2D], "Подходят JPG"),
            ("image/png", "big.png", PngLargerThanLimit(), "5 МБ"),
            ("image/jpeg", "note.txt", "это не снимок"u8.ToArray(), "content type"),
            ("image/jpeg", "broken.jpg", [0xFF, 0xD8, 0xFF, 0x00, 0x11, 0x22], "File is not a valid image."),
        };

        foreach (var item in cases)
        {
            var response = await UploadAsync(AppRoles.Manager, OwnerId, item.Type, item.Name, item.Bytes);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var text = await response.Content.ReadAsStringAsync();
            ProblemText(text).Should().Contain(item.Text);
        }

        (await CountFilesAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk4_PublicPreview_Then404AfterDelete()
    {
        var jpeg = await JpegWithGpsAsync();
        var uploaded = await UploadAsync(AppRoles.Manager, OwnerId, "image/jpeg", "trip.jpg", jpeg);
        uploaded.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await uploaded.Content.ReadFromJsonAsync<TravelAgency.Media.Application.Features.Upload.UploadMediaResponse>();

        var first = await _client.GetAsync($"/media/files/{body!.Id}/w800");
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        first.Content.Headers.ContentType?.MediaType.Should().StartWith("image/");

        var deleted = await SendAsync(HttpMethod.Delete, $"/media/{body.Id}", AppRoles.Manager, OwnerId);
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var second = await _client.GetAsync($"/media/files/{body.Id}/w800");
        second.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<HttpResponseMessage> UploadAsync(
        string role,
        string userId,
        string contentType,
        string fileName,
        byte[] bytes)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/media/upload?purpose=trip-photo");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", JwtTokenHelper.GenerateToken(userId, role));
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        request.Content = form;
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string role, string userId)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", JwtTokenHelper.GenerateToken(userId, role));
        return await _client.SendAsync(request);
    }

    private async Task<int> CountFilesAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        return await db.MediaFiles.CountAsync();
    }

    private static string ProblemText(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var parts = new List<string>();
        if (root.TryGetProperty("detail", out var detail) && detail.GetString() is { } detailText)
            parts.Add(detailText);
        if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in errors.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Array)
                    continue;
                parts.AddRange(property.Value.EnumerateArray().Select(item => item.GetString() ?? ""));
            }
        }

        return string.Join('\n', parts);
    }

    private static async Task<byte[]> JpegWithGpsAsync()
    {
        using var image = new Image<Rgba32>(32, 24, new Rgba32(40, 90, 70));
        image.Metadata.ExifProfile = new ExifProfile();
        image.Metadata.ExifProfile.SetValue(ExifTag.GPSLatitudeRef, "N");
        image.Metadata.ExifProfile.SetValue(ExifTag.GPSLatitude, [new Rational(55, 1), new Rational(0, 1), new Rational(0, 1)]);
        image.Metadata.ExifProfile.SetValue(ExifTag.GPSLongitudeRef, "E");
        image.Metadata.ExifProfile.SetValue(ExifTag.GPSLongitude, [new Rational(37, 1), new Rational(0, 1), new Rational(0, 1)]);
        var ms = new MemoryStream();
        await image.SaveAsJpegAsync(ms);
        return ms.ToArray();
    }

    private static void AssertHasGps(byte[] bytes)
    {
        using var image = Image.Load(new MemoryStream(bytes));
        image.Metadata.ExifProfile.Should().NotBeNull();
        image.Metadata.ExifProfile!.TryGetValue(ExifTag.GPSLatitude, out _).Should().BeTrue();
    }

    private static void AssertNoGps(byte[] bytes)
    {
        using var image = Image.Load(new MemoryStream(bytes));
        var exif = image.Metadata.ExifProfile;
        if (exif is null)
            return;
        exif.TryGetValue(ExifTag.GPSLatitude, out _).Should().BeFalse();
        exif.TryGetValue(ExifTag.GPSLongitude, out _).Should().BeFalse();
    }

    private static byte[] PngLargerThanLimit()
    {
        var bytes = new byte[TripPhotoSizes.MaxFileSizeBytes + 1];
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(bytes, 0);
        return bytes;
    }
}
