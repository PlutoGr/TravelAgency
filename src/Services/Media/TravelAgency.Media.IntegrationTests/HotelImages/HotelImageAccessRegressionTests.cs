using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Media.IntegrationTests.HotelImages;

public sealed class HotelImageAccessRegressionTests : IClassFixture<HotelImageFixture>
{
    private readonly HotelImageFixture _fixture;

    public HotelImageAccessRegressionTests(HotelImageFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Tk30_PrivateFilesStayClosed_AndPreviousPublicPurposesStayOpen()
    {
        var general = await SeedAsync(MediaPurposes.General, isPublic: false, TourImageSizes.W800);
        var draftTour = await SeedAsync(MediaPurposes.TourImage, isPublic: false, TourImageSizes.W800);
        var publishedTour = await SeedAsync(MediaPurposes.TourImage, isPublic: true, TourImageSizes.W800);
        var avatar = await SeedAsync(MediaPurposes.Avatar, isPublic: true, AvatarSizes.A256);
        var trip = await SeedAsync(MediaPurposes.TripPhoto, isPublic: true, TourImageSizes.W800);
        var chat = await SeedChatAsync();

        using var http = new HttpClient { BaseAddress = new Uri(_fixture.Address) };
        (await http.GetAsync($"/media/files/{general.Id}/w800")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await http.GetAsync($"/media/files/{draftTour.Id}/w800")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await http.GetAsync($"/media/files/{chat.Id}/w800")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await http.GetAsync($"/media/files/{publishedTour.Id}/w800")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await http.GetAsync($"/media/files/{avatar.Id}/{AvatarSizes.A256}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await http.GetAsync($"/media/files/{trip.Id}/w800")).StatusCode.Should().Be(HttpStatusCode.OK);

        using var chatRequest = new HttpRequestMessage(HttpMethod.Get, $"/media/{chat.Id}");
        chatRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", JwtTokenHelper.GenerateToken(chat.OwnerId, AppRoles.Client));
        var chatResponse = await http.SendAsync(chatRequest);
        chatResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    private async Task<MediaFile> SeedAsync(string purpose, bool isPublic, string sizeCode)
    {
        var bytes = HotelImageBytes.Jpeg(seed: (byte)purpose.Length);
        await using var scope = _fixture.Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
        var storage = scope.ServiceProvider.GetRequiredService<TravelAgency.Media.Application.Interfaces.IStorageService>();
        var id = Guid.NewGuid();
        var key = $"seed/{id:N}/file.jpg";
        await using (var stream = new MemoryStream(bytes, writable: false))
            await storage.UploadAsync(stream, key, "image/jpeg");
        var preview = key + "-preview-" + sizeCode;
        await using (var stream = new MemoryStream(bytes, writable: false))
            await storage.UploadAsync(stream, preview, "image/jpeg");

        var file = MediaFile.Create("seed.jpg", "image/jpeg", bytes.Length, key, Guid.NewGuid().ToString(), purpose, 640, 360, id);
        file.AddThumbnail(preview, 200, 100, sizeCode);
        if (isPublic)
            file.MarkPublic();
        await repo.AddAsync(file);
        await repo.SaveChangesAsync();
        return file;
    }

    private async Task<MediaFile> SeedChatAsync()
    {
        await using var scope = _fixture.Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
        var owner = Guid.NewGuid();
        var file = MediaFile.Create(
            "chat.pdf",
            "application/pdf",
            12,
            "quarantine/chat.pdf",
            owner.ToString(),
            MediaPurposes.ChatAttachment,
            chatClientId: owner,
            scanStatus: ScanStatuses.Pending);
        await repo.AddAsync(file);
        await repo.SaveChangesAsync();
        return file;
    }
}
