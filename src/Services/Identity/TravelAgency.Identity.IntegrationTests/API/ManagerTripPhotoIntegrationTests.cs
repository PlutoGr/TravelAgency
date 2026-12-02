using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using TravelAgency.Identity.Application.Features.Profile;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Infrastructure.Persistence;
using TravelAgency.Identity.Infrastructure.Services;

namespace TravelAgency.Identity.IntegrationTests.API;

public class ManagerTripPhotoIntegrationTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private const string SigningKey = "TestSigningKeyWithAtLeast32CharactersForHMAC";
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0x00, 0x11, 0x22];

    private readonly CustomWebApplicationFactory _factory;

    public ManagerTripPhotoIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        _factory.TripPhotos.Reset();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.ManagerTripPhotos.RemoveRange(db.ManagerTripPhotos);
        db.Users.RemoveRange(db.Users);
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Tk5_Upload_IsVisibleToClient_AndMissingGalleryIsEmpty()
    {
        var manager = await SeedAsync(UserRole.Manager, "marina.photo@example.com");
        var other = await SeedAsync(UserRole.Manager, "petr.photo@example.com");
        var client = await SeedAsync(UserRole.Client, "client.photo@example.com");

        var saved = await PostPhotoAsync(manager.Id, "Manager");
        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        HeaderValue(saved, "Cache-Control").Should().Contain("no-store");
        var savedPhotos = Photos(await saved.Content.ReadAsStringAsync());
        savedPhotos.Should().ContainSingle();
        savedPhotos[0].GetProperty("url").GetString().Should().Be(ProfileMapper.BuildMediaUrl(_factory.TripPhotos.Uploaded[0], "w800"));
        savedPhotos[0].GetProperty("fullUrl").GetString().Should().Be(ProfileMapper.BuildMediaUrl(_factory.TripPhotos.Uploaded[0], "w1600"));

        var seen = await GetCardAsync(manager.Id, client.Id, "Client");
        seen.StatusCode.Should().Be(HttpStatusCode.OK);
        Photos(await seen.Content.ReadAsStringAsync()).Select(item => item.GetProperty("id").GetGuid())
            .Should().Equal(savedPhotos[0].GetProperty("id").GetGuid());

        var empty = await GetCardAsync(other.Id, client.Id, "Client");
        empty.StatusCode.Should().Be(HttpStatusCode.OK);
        Photos(await empty.Content.ReadAsStringAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Tk6_AdminAddsOwnPhoto_ClientForbidden_GuestUnauthorized()
    {
        var admin = await SeedAsync(UserRole.Admin, "anna.photo@example.com");
        var client = await SeedAsync(UserRole.Client, "guest.photo@example.com");

        var added = await PostPhotoAsync(admin.Id, "Admin");
        added.StatusCode.Should().Be(HttpStatusCode.OK);
        Photos(await added.Content.ReadAsStringAsync()).Should().ContainSingle();

        var forbidden = await PostPhotoAsync(client.Id, "Client");
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountPhotosAsync(client.Id)).Should().Be(0);

        var guest = new HttpRequestMessage(HttpMethod.Post, "/identity/me/manager-card/photos")
        {
            Content = PhotoContent()
        };
        var anonymous = await _factory.CreateClient().SendAsync(guest);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await CountPhotosAsync(client.Id)).Should().Be(0);
        (await CountPhotosAsync(admin.Id)).Should().Be(1);
    }

    [Fact]
    public async Task Tk7_SeventhPhoto_IsRejected_AndTheFileIsRemoved()
    {
        var manager = await SeedAsync(UserRole.Manager, "limit.photo@example.com");
        for (var i = 0; i < ManagerTripPhoto.MaxPerUser; i++)
            (await PostPhotoAsync(manager.Id, "Manager")).StatusCode.Should().Be(HttpStatusCode.OK);

        var before = _factory.TripPhotos.Uploaded.ToArray();
        before.Should().HaveCount(6);
        var extra = await PostPhotoAsync(manager.Id, "Manager");
        extra.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using (var limitDoc = JsonDocument.Parse(await extra.Content.ReadAsStringAsync()))
        {
            limitDoc.RootElement.GetProperty("detail").GetString().Should().Contain("6");
        }

        _factory.TripPhotos.Uploaded.Should().HaveCount(7);
        _factory.TripPhotos.Deleted.Should().Contain(_factory.TripPhotos.Uploaded[6]);
        (await CountPhotosAsync(manager.Id)).Should().Be(6);
        Photos(await (await GetCardAsync(manager.Id, manager.Id, "Manager")).Content.ReadAsStringAsync())
            .Should().HaveCount(6);
    }

    [Fact]
    public async Task Tk8_PhotosStayInAddOrder()
    {
        var manager = await SeedAsync(UserRole.Manager, "order.photo@example.com");
        foreach (var _ in new[] { "a", "b", "c" })
            (await PostPhotoAsync(manager.Id, "Manager")).StatusCode.Should().Be(HttpStatusCode.OK);

        var card = await GetCardAsync(manager.Id, manager.Id, "Manager");
        var urls = Photos(await card.Content.ReadAsStringAsync()).Select(item => item.GetProperty("url").GetString()).ToArray();
        urls.Should().Equal(_factory.TripPhotos.Uploaded.Select(id => ProfileMapper.BuildMediaUrl(id, "w800")));
    }

    [Fact]
    public async Task Tk9_DeleteOwnPhoto_OtherAndUnknownAre404()
    {
        var first = await SeedAsync(UserRole.Manager, "m1.photo@example.com");
        var second = await SeedAsync(UserRole.Manager, "m2.photo@example.com");
        (await PostPhotoAsync(first.Id, "Manager")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PostPhotoAsync(second.Id, "Manager")).StatusCode.Should().Be(HttpStatusCode.OK);
        var firstCard = Photos(await (await GetCardAsync(first.Id, first.Id, "Manager")).Content.ReadAsStringAsync());
        var secondCard = Photos(await (await GetCardAsync(second.Id, second.Id, "Manager")).Content.ReadAsStringAsync());
        var ownId = firstCard[0].GetProperty("id").GetGuid();
        var otherId = secondCard[0].GetProperty("id").GetGuid();

        var removed = await DeletePhotoAsync(first.Id, "Manager", ownId);
        removed.StatusCode.Should().Be(HttpStatusCode.OK);
        Photos(await removed.Content.ReadAsStringAsync()).Should().BeEmpty();
        _factory.TripPhotos.Deleted.Should().Contain(_factory.TripPhotos.Uploaded[0]);

        var foreign = await DeletePhotoAsync(first.Id, "Manager", otherId);
        foreign.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var missing = await DeletePhotoAsync(first.Id, "Manager", Guid.NewGuid());
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);

        Photos(await (await GetCardAsync(second.Id, second.Id, "Manager")).Content.ReadAsStringAsync())
            .Select(item => item.GetProperty("id").GetGuid())
            .Should().Equal(otherId);
    }

    [Fact]
    public async Task Tk10_MediaUploadError_DoesNotCreateALink()
    {
        var manager = await SeedAsync(UserRole.Manager, "fail.photo@example.com");
        _factory.TripPhotos.UploadError = new InvalidOperationException("media down");

        var response = await PostPhotoAsync(manager.Id, "Manager");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using (var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetProperty("detail").GetString()
                .Should().Be("Не удалось загрузить фото. Попробуйте ещё раз.");
        }
        (await CountPhotosAsync(manager.Id)).Should().Be(0);
        _factory.TripPhotos.Uploaded.Should().BeEmpty();
    }

    [Fact]
    public async Task Tk11_MediaDeleteError_StillRemovesTheLink()
    {
        var manager = await SeedAsync(UserRole.Manager, "unlink.photo@example.com");
        var saved = await PostPhotoAsync(manager.Id, "Manager");
        var photoId = Photos(await saved.Content.ReadAsStringAsync())[0].GetProperty("id").GetGuid();
        _factory.TripPhotos.DeleteError = new InvalidOperationException("storage down");

        var response = await DeletePhotoAsync(manager.Id, "Manager", photoId);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        Photos(await response.Content.ReadAsStringAsync()).Should().BeEmpty();
        (await CountPhotosAsync(manager.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Tk12_PatchWithPhotos_LeavesTheGallery()
    {
        var manager = await SeedAsync(UserRole.Manager, "patch.photo@example.com");
        (await PostPhotoAsync(manager.Id, "Manager")).StatusCode.Should().Be(HttpStatusCode.OK);
        var before = Photos(await (await GetCardAsync(manager.Id, manager.Id, "Manager")).Content.ReadAsStringAsync())
            .Select(item => item.GetProperty("id").GetGuid()).ToArray();

        var body = """
            {"position":"Гид","tourismSince":2014,"about":"Текст","tags":["Море"],"photos":[{"id":"00000000-0000-0000-0000-000000000001","url":"/x","fullUrl":"/y"}]}
            """;
        var response = await SendAsync(HttpMethod.Patch, "/identity/me/manager-card", manager.Id, "Manager", body);
        response.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.OK);

        var after = Photos(await (await GetCardAsync(manager.Id, manager.Id, "Manager")).Content.ReadAsStringAsync())
            .Select(item => item.GetProperty("id").GetGuid()).ToArray();
        after.Should().Equal(before);
    }

    private async Task<User> SeedAsync(UserRole role, string email)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var user = User.Create(email, new PasswordHasherService().Hash("Password1"), "Марина", "Иванова", "+79990001122", role);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<int> CountPhotosAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        return await db.ManagerTripPhotos.CountAsync(photo => photo.UserId == userId);
    }

    private Task<HttpResponseMessage> PostPhotoAsync(Guid userId, string role) =>
        SendAsync(HttpMethod.Post, "/identity/me/manager-card/photos", userId, role, content: PhotoContent());

    private Task<HttpResponseMessage> DeletePhotoAsync(Guid userId, string role, Guid photoId) =>
        SendAsync(HttpMethod.Delete, $"/identity/me/manager-card/photos/{photoId}", userId, role);

    private Task<HttpResponseMessage> GetCardAsync(Guid targetId, Guid viewerId, string role) =>
        SendAsync(HttpMethod.Get, $"/identity/users/{targetId}/manager-card", viewerId, role);

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string url,
        Guid userId,
        string role,
        string? json = null,
        HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Jwt(userId, role));
        if (json is not null)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        else if (content is not null)
            request.Content = content;
        return await _factory.CreateClient().SendAsync(request);
    }

    private static MultipartFormDataContent PhotoContent()
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Jpeg);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "file", "trip.jpg");
        return form;
    }

    private static List<JsonElement> Photos(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("photos").EnumerateArray().Select(item => item.Clone()).ToList();
    }

    private static string HeaderValue(HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues(name, out var values))
            return string.Join(", ", values);
        if (response.Content.Headers.TryGetValues(name, out var contentValues))
            return string.Join(", ", contentValues);
        return string.Empty;
    }

    private static string Jwt(Guid userId, string role)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, "viewer@example.com"),
            new Claim(ClaimTypes.Role, role),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey));
        var token = new JwtSecurityToken(
            issuer: "TestIssuer",
            audience: "TestAudience",
            claims: claims,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
