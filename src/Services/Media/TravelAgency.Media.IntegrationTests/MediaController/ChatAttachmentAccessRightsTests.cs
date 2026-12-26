using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Media.Infrastructure.Persistence;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Media.IntegrationTests.MediaController;

public class ChatAttachmentAccessRightsTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public ChatAttachmentAccessRightsTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _factory.EnsureDatabaseCreated();
        Reset();
    }

    [Fact]
    public async Task Tk16_ManagerWithoutRight_ForeignChatFilePreviewAndStatus_AreHidden()
    {
        var owner = Guid.NewGuid();
        var chatClient = Guid.NewGuid();
        var managerA = Guid.NewGuid();
        var id = await CleanJpeg(owner, chatClient);
        _factory.ChatAccess
            .CanAccessAsync(managerA, AppRoles.Manager, Arg.Any<IReadOnlyList<string>>(), chatClient, Arg.Any<CancellationToken>())
            .Returns(false);
        (await Send(HttpMethod.Get, $"/media/{id}", managerA, AppRoles.Manager, [])).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
        (await Send(HttpMethod.Get, $"/media/{id}/preview", managerA, AppRoles.Manager, [])).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
        var status = await Send(HttpMethod.Get, $"/media/files/status?ids={id}", managerA, AppRoles.Manager, []);
        status.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await status.Content.ReadFromJsonAsync<StatusBody>(Json);
        body!.Files.Should().BeEmpty();
    }

    [Fact]
    public async Task Tk17_ManagerWithoutRight_UploadIntoForeignChat_Is403AndStoresNothing()
    {
        var managerA = Guid.NewGuid();
        var chatClient = Guid.NewGuid();
        _factory.ChatAccess
            .CanAccessAsync(managerA, AppRoles.Manager, Arg.Any<IReadOnlyList<string>>(), chatClient, Arg.Any<CancellationToken>())
            .Returns(false);
        var before = await CountAsync();

        var uploaded = await Upload(managerA, AppRoles.Manager, [], chatClient);
        uploaded.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk18_OwnFreeOthersAdminAndClient_KeepChatAttachmentAccess()
    {
        var owner = Guid.NewGuid();
        var chatClient = Guid.NewGuid();
        var managerA = Guid.NewGuid();
        var managerB = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var id = await CleanJpeg(owner, chatClient);
        (await Send(HttpMethod.Get, $"/media/{id}", managerA, AppRoles.Manager, [])).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await Send(HttpMethod.Get, $"/media/{id}", managerB, AppRoles.Manager, [ManagerRights.OthersClients])).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await Send(HttpMethod.Get, $"/media/{id}", adminId, AppRoles.Admin, ManagerRights.All)).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await Send(HttpMethod.Get, $"/media/{id}", chatClient, AppRoles.Client, [])).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await Send(HttpMethod.Get, $"/media/{id}", owner, AppRoles.Manager, [])).StatusCode
            .Should().Be(HttpStatusCode.OK);

        (await Upload(managerA, AppRoles.Manager, [], chatClient)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await Upload(managerB, AppRoles.Manager, [ManagerRights.OthersClients], chatClient)).StatusCode
            .Should().Be(HttpStatusCode.Created);
        (await Upload(adminId, AppRoles.Admin, ManagerRights.All, chatClient)).StatusCode
            .Should().Be(HttpStatusCode.Created);
        (await Upload(chatClient, AppRoles.Client, [], null)).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private void Reset()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        db.Database.ExecuteSqlRaw("DELETE FROM \"MediaFileThumbnails\";");
        db.Database.ExecuteSqlRaw("DELETE FROM \"MediaFiles\";");
        _factory.Accounts.FindAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => new UserAccount(call.Arg<Guid>(), AppRoles.Client));
        _factory.Antivirus.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(new AntivirusScanResult(AntivirusVerdict.Clean, null));
        _factory.Clock.UtcNow = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
        _factory.ChatAccess
            .CanAccessAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
    }

    private async Task<Guid> CleanJpeg(Guid ownerId, Guid chatClientId)
    {
        var uploaded = await Upload(ownerId, ownerId == chatClientId ? AppRoles.Client : AppRoles.Manager, [], chatClientId);
        uploaded.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await uploaded.Content.ReadFromJsonAsync<UploadMediaResponse>(Json))!.Id;
        await using var scope = _factory.Services.CreateAsyncScope();
        var scanner = scope.ServiceProvider.GetRequiredService<IQuarantineScanner>();
        await scanner.ScanPendingAsync(CancellationToken.None);
        return id;
    }

    private async Task<HttpResponseMessage> Upload(
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        Guid? clientId)
    {
        var path = "/media/upload?purpose=chat-attachment";
        if (clientId is Guid id)
            path += "&clientId=" + id;
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            JwtTokenHelper.GenerateToken(userId.ToString(), role, rights));
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(Jpeg());
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        content.Add(file, "file", "photo.jpg");
        request.Content = content;
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> Send(
        HttpMethod method,
        string path,
        Guid userId,
        string role,
        IReadOnlyList<string> rights)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            JwtTokenHelper.GenerateToken(userId.ToString(), role, rights));
        return await _client.SendAsync(request);
    }

    private async Task<int> CountAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        return await db.MediaFiles.CountAsync();
    }

    private static byte[] Jpeg() => [0xFF, 0xD8, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00];

    private sealed record StatusBody(IReadOnlyList<StatusItem> Files);

    private sealed record StatusItem(Guid Id, string? ScanStatus);

    private sealed record UploadMediaResponse(Guid Id);
}
