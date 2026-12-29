using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;
using TravelAgency.Gateway.Configuration;
using TravelAgency.Shared.Contracts.Authorization;
using Yarp.ReverseProxy.Configuration;

namespace TravelAgency.Gateway.Tests.Integration;

/// <summary>
/// Verifies that YARP correctly routes and transforms paths for anonymous and
/// authenticated routes. Uses a mock HTTP backend that echoes the received path.
/// </summary>
public class YarpRoutingIntegrationTests : IClassFixture<YarpRoutingFixture>
{
    private readonly YarpRoutingFixture _fixture;

    public YarpRoutingIntegrationTests(YarpRoutingFixture fixture)
    {
        _fixture = fixture;
    }

    private HttpClient CreateClient(bool withAuth = false)
    {
        var client = _fixture.Factory.CreateClient();
        if (withAuth)
        {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client));
        }
        return client;
    }

    private HttpClient CreateClientForRole(string role, params string[] rights)
    {
        var client = _fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", Helpers.JwtTokenHelper.GenerateToken(role: role, rights: rights));
        return client;
    }

    private static async Task<string> GetEchoedPathAsync(HttpResponseMessage response)
    {
        var echo = await ReadEchoAsync(response);
        return echo.Path;
    }

    private static async Task<(string Path, string RouteId)> ReadEchoAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        var path = doc.RootElement.GetProperty("path").GetString() ?? string.Empty;
        var routeId = doc.RootElement.TryGetProperty("routeId", out var route)
            ? route.GetString() ?? string.Empty
            : string.Empty;
        return (path, routeId);
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, string url, string? accessTokenCookie = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (!string.IsNullOrEmpty(accessTokenCookie))
        {
            request.Headers.TryAddWithoutValidation("Cookie", $"access_token={accessTokenCookie}");
        }

        if (method == HttpMethod.Post)
        {
            request.Content = new StringContent(string.Empty);
        }

        return request;
    }

    [Fact]
    public async Task Auth_GetMe_ProxiesToIdentityMe()
    {
        // Arrange
        var client = CreateClient(withAuth: false);

        // Act
        var response = await client.GetAsync("/api/v1/auth/me");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var path = await GetEchoedPathAsync(response);
        Assert.Equal("/identity/me", path);
    }

    [Theory]
    [InlineData("PATCH", "/api/v1/auth/me", "/identity/me")]
    [InlineData("POST", "/api/v1/auth/me/avatar", "/identity/me/avatar")]
    [InlineData("DELETE", "/api/v1/auth/me/avatar", "/identity/me/avatar")]
    public async Task Auth_ProfileAndAvatarMethods_ProxyToIdentity(string method, string url, string expectedPath)
    {
        var client = CreateClient(withAuth: false);
        using var request = CreateRequest(new HttpMethod(method), url);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await ReadEchoAsync(response);
        Assert.Equal("auth-route", echo.RouteId);
        Assert.Equal(expectedPath, echo.Path);
    }

    [Fact]
    public async Task Auth_PostLogin_ProxiesToIdentityLogin()
    {
        // Arrange
        var client = CreateClient(withAuth: false);

        // Act
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "test@test.com", password = "x" });

        // Assert: the echo has no tokens, so the gateway answers 502 with an empty body.
        // The rewritten path is visible on the mock, which did receive the login.
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(string.Empty, await response.Content.ReadAsStringAsync());
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Contains("/identity/login", _fixture.MockServer.RequestPaths);
    }

    [Fact]
    public async Task Catalog_GetTours_ProxiesToCatalogTours()
    {
        // Arrange
        var client = CreateClient(withAuth: false);

        // Act
        var response = await client.GetAsync("/api/v1/catalog/tours");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var path = await GetEchoedPathAsync(response);
        Assert.Equal("/catalog/tours", path);
    }

    [Fact]
    public async Task Bookings_GetMy_WithJwt_ProxiesToBookingsMy()
    {
        // Arrange
        var client = CreateClient(withAuth: true);

        // Act
        var response = await client.GetAsync("/api/v1/bookings/my");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var path = await GetEchoedPathAsync(response);
        Assert.Equal("/bookings/my", path);
    }

    [Fact]
    public async Task Bookings_GetMy_WithoutJwt_Returns401()
    {
        // Arrange
        var client = CreateClient(withAuth: false);

        // Act
        var response = await client.GetAsync("/api/v1/bookings/my");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Favorites_Get_WithJwt_ProxiesToFavorites()
    {
        // Arrange
        var client = CreateClient(withAuth: true);

        // Act
        var response = await client.GetAsync("/api/v1/favorites");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var path = await GetEchoedPathAsync(response);
        Assert.Equal("/favorites", path);
    }

    [Fact]
    public async Task Chat_PostHubNegotiate_WithAccessTokenCookie_SelectsChatHubRoute()
    {
        // Arrange — dev nginx strips Authorization; the JWT arrives as the access_token cookie.
        var client = CreateClient(withAuth: false);
        var token = Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client);
        var request = CreateRequest(HttpMethod.Post, "/api/v1/chat/hubs/chat/negotiate?negotiateVersion=1", token);

        // Act
        var response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await ReadEchoAsync(response);
        Assert.Equal("chat-hub-route", echo.RouteId);
        Assert.Equal("/hubs/chat/negotiate", echo.Path);
    }

    [Fact]
    public async Task Chat_PostHubNegotiate_WithAccessTokenQuery_SelectsChatHubRoute()
    {
        // Arrange — SignalR WebSocket clients pass the JWT as the access_token query value.
        var client = CreateClient(withAuth: false);
        var token = Uri.EscapeDataString(Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client));

        // Act
        var response = await client.SendAsync(CreateRequest(
            HttpMethod.Post,
            $"/api/v1/chat/hubs/chat/negotiate?negotiateVersion=1&access_token={token}"));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await ReadEchoAsync(response);
        Assert.Equal("chat-hub-route", echo.RouteId);
        Assert.Equal("/hubs/chat/negotiate", echo.Path);
    }

    [Theory]
    [InlineData("ACCESS_TOKEN")]
    [InlineData("Access_Token")]
    public async Task Chat_PostHubNegotiate_WithCaseVariantAccessTokenQuery_SelectsChatHubRoute(string queryKey)
    {
        // Arrange — Request.Query compares keys without case, which the nginx mask in #45 matches with ~*.
        var client = CreateClient(withAuth: false);
        var token = Uri.EscapeDataString(Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client));

        // Act
        var response = await client.SendAsync(CreateRequest(
            HttpMethod.Post,
            $"/api/v1/chat/hubs/chat/negotiate?negotiateVersion=1&{queryKey}={token}"));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await ReadEchoAsync(response);
        Assert.Equal("chat-hub-route", echo.RouteId);
        Assert.Equal("/hubs/chat/negotiate", echo.Path);
    }

    [Fact]
    public async Task Chat_PostHubNegotiate_WithoutAuth_Returns401()
    {
        // Arrange
        var client = CreateClient(withAuth: false);

        // Act
        var response = await client.SendAsync(CreateRequest(HttpMethod.Post, "/api/v1/chat/hubs/chat/negotiate"));

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Chat_GetBookingMessages_WithAccessTokenQueryOnly_Returns401()
    {
        // Arrange — a query token must not authenticate chat REST. URLs are logged and stored in history.
        var client = CreateClient(withAuth: false);
        var token = Uri.EscapeDataString(Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client));
        var bookingId = Guid.NewGuid();

        // Act
        var response = await client.GetAsync($"/api/v1/chat/booking/{bookingId}/messages?access_token={token}");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Chat_GetHubsLookalike_WithAccessTokenQueryOnly_Returns401()
    {
        // Arrange — "/api/v1/chat/hubsX" shares a string prefix with the hub but is a different segment.
        var client = CreateClient(withAuth: false);
        var token = Uri.EscapeDataString(Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client));

        // Act
        var response = await client.GetAsync($"/api/v1/chat/hubsX?access_token={token}");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Bookings_Get_WithAccessTokenQueryOnly_Returns401()
    {
        // Arrange — neighbouring routes stay closed to a token parked in the query string.
        var client = CreateClient(withAuth: false);
        var token = Uri.EscapeDataString(Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client));

        // Act
        var response = await client.GetAsync($"/api/v1/bookings?access_token={token}");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("ACCESS_TOKEN")]
    [InlineData("Access_Token")]
    public async Task Bookings_Get_WithCaseVariantAccessTokenQueryOnly_Returns401(string queryKey)
    {
        // Arrange — a case variant that authenticates the hub must not open other routes.
        var client = CreateClient(withAuth: false);
        var token = Uri.EscapeDataString(Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client));

        // Act
        var response = await client.GetAsync($"/api/v1/bookings?{queryKey}={token}");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Chat_DeleteHub_WithAccessTokenCookie_SelectsChatHubRoute()
    {
        // Arrange — SignalR long polling sends DELETE /hubs/chat?id=... when the connection stops.
        var client = CreateClient(withAuth: false);
        var token = Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client);
        var request = CreateRequest(HttpMethod.Delete, "/api/v1/chat/hubs/chat?id=x", token);

        // Act
        var response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await ReadEchoAsync(response);
        Assert.Equal("chat-hub-route", echo.RouteId);
        Assert.Equal("/hubs/chat", echo.Path);
    }

    [Fact]
    public async Task Chat_GetBookingMessages_WithAccessTokenCookie_SelectsChatRoute()
    {
        // Arrange — REST must stay on chat-route (prefix /api/v1 only), even though hub Order is lower.
        var client = CreateClient(withAuth: false);
        var token = Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client);
        var bookingId = Guid.NewGuid();
        var request = CreateRequest(HttpMethod.Get, $"/api/v1/chat/booking/{bookingId}/messages", token);

        // Act
        var response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await ReadEchoAsync(response);
        Assert.Equal("chat-route", echo.RouteId);
        Assert.Equal($"/chat/booking/{bookingId}/messages", echo.Path);
    }

    [Fact(Timeout = 15000)]
    public async Task Chat_WebSocket_WithAccessTokenCookie_ProxiesToHubsChat()
    {
        // Arrange — same-origin browser sends the access_token cookie on the WebSocket handshake.
        var token = Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client);

        // Act
        var echo = await ConnectHubWebSocketAsync(socket =>
        {
            var http = _fixture.Factory.CreateClient();
            socket.Options.Cookies = new CookieContainer();
            socket.Options.Cookies.Add(http.BaseAddress!, new Cookie("access_token", token));
        }, "id=connection-1");

        // Assert — upgrade reached chat-service at the hub path, no HTTP fallback.
        Assert.Equal("chat-hub-route", echo.RouteId);
        Assert.Equal("/hubs/chat", echo.Path);
    }

    [Fact(Timeout = 15000)]
    public async Task Chat_WebSocket_WithAccessTokenQuery_ProxiesToHubsChat()
    {
        // Arrange — SignalR puts the JWT in the access_token query when the handshake cannot set Authorization.
        var token = Uri.EscapeDataString(Helpers.JwtTokenHelper.GenerateToken(role: AppRoles.Client));

        // Act
        var echo = await ConnectHubWebSocketAsync(_ => { }, $"id=connection-1&access_token={token}");

        // Assert
        Assert.Equal("chat-hub-route", echo.RouteId);
        Assert.Equal("/hubs/chat", echo.Path);
    }

    [Fact(Timeout = 15000)]
    public async Task Chat_WebSocket_WithoutAuth_IsRejected()
    {
        using var http = _fixture.Factory.CreateClient();
        var uri = new UriBuilder(http.BaseAddress!)
        {
            Scheme = "ws",
            Path = "/api/v1/chat/hubs/chat"
        }.Uri;

        using var socket = new ClientWebSocket();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var ex = await Assert.ThrowsAnyAsync<WebSocketException>(() => socket.ConnectAsync(uri, cts.Token));
        Assert.Contains("401", ex.Message, StringComparison.Ordinal);
    }

    private async Task<(string Path, string RouteId)> ConnectHubWebSocketAsync(
        Action<ClientWebSocket> configure,
        string query)
    {
        using var http = _fixture.Factory.CreateClient();
        var uri = new UriBuilder(http.BaseAddress!)
        {
            Scheme = "ws",
            Path = "/api/v1/chat/hubs/chat",
            Query = query
        }.Uri;

        using var socket = new ClientWebSocket();
        configure(socket);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await socket.ConnectAsync(uri, cts.Token);

        var buffer = new byte[512];
        var received = await socket.ReceiveAsync(buffer, cts.Token);
        var json = Encoding.UTF8.GetString(buffer, 0, received.Count);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(WebSocketState.Open, socket.State);
        var path = doc.RootElement.GetProperty("path").GetString() ?? string.Empty;
        var routeId = doc.RootElement.GetProperty("routeId").GetString() ?? string.Empty;

        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
        return (path, routeId);
    }

    [Fact]
    public async Task Media_Presign_IsNotExposedThroughGateway()
    {
        var anonymous = CreateClient(withAuth: false);
        var authenticated = CreateClient(withAuth: true);

        var get = await anonymous.GetAsync("/api/v1/media/presign");
        var post = await authenticated.PostAsync("/api/v1/media/presign", new StringContent("{}"));

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }

    [Fact]
    public async Task Media_PublicFile_AnonymousGet_SelectsPublicRoute()
    {
        var client = CreateClient(withAuth: false);

        var response = await client.GetAsync("/api/v1/media/files/11111111-1111-1111-1111-111111111111/w800");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("media-files-public-route", (await ReadEchoAsync(response)).RouteId);
        Assert.Equal("/media/files/11111111-1111-1111-1111-111111111111/w800", await GetEchoedPathAsync(response));
    }

    [Fact]
    public async Task Media_FileStatus_AuthenticatedGet_DoesNotUsePublicCatchAll()
    {
        var guest = CreateClient(withAuth: false);
        var client = CreateClient(withAuth: true);

        var anonymous = await guest.GetAsync("/api/v1/media/files/status?ids=11111111-1111-1111-1111-111111111111");
        var response = await client.GetAsync("/api/v1/media/files/status?ids=11111111-1111-1111-1111-111111111111");

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("media-files-status-route", (await ReadEchoAsync(response)).RouteId);
        Assert.Equal("/media/files/status", await GetEchoedPathAsync(response));
    }

    [Fact]
    public async Task Media_PublicFile_Post_DoesNotUseAnonymousRoute()
    {
        var client = CreateClientForRole(AppRoles.Manager);

        var response = await client.PostAsync(
            "/api/v1/media/files/11111111-1111-1111-1111-111111111111/w800",
            new StringContent(string.Empty));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("media-route", (await ReadEchoAsync(response)).RouteId);
    }

    [Fact]
    public async Task Media_ManageFile_ManagerGet_SelectsManageRoute()
    {
        var client = CreateClientForRole(AppRoles.Manager);

        var response = await client.GetAsync("/api/v1/media/manage/files/11111111-1111-1111-1111-111111111111/w200");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("media-manage-files-route", (await ReadEchoAsync(response)).RouteId);
        Assert.Equal("/media/manage/files/11111111-1111-1111-1111-111111111111/w200", await GetEchoedPathAsync(response));
    }

    [Fact]
    public async Task Media_ManageFile_AdminGet_SelectsManageRoute()
    {
        var client = CreateClientForRole(AppRoles.Admin);

        var response = await client.GetAsync("/api/v1/media/manage/files/11111111-1111-1111-1111-111111111111/w1600");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("media-manage-files-route", (await ReadEchoAsync(response)).RouteId);
    }

    [Fact]
    public async Task Media_ManageFile_ClientGet_Returns403()
    {
        var client = CreateClientForRole(AppRoles.Client);

        var response = await client.GetAsync("/api/v1/media/manage/files/11111111-1111-1111-1111-111111111111/w200");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Media_ManageFile_GuestGet_Returns401()
    {
        var client = CreateClient(withAuth: false);

        var response = await client.GetAsync("/api/v1/media/manage/files/11111111-1111-1111-1111-111111111111/w200");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Media_Upload_GuestPost_Returns401()
    {
        var client = CreateClient(withAuth: false);

        var response = await client.PostAsync("/api/v1/media/upload?purpose=tour-image", new StringContent(string.Empty));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Media_GrpcPath_IsNotRoutedThroughGateway()
    {
        var client = CreateClient(withAuth: false);

        var root = await client.PostAsync("/media.MediaService/GetMediaFiles", new StringContent(string.Empty));
        var underApi = await client.PostAsync("/api/v1/media.MediaService/MarkMediaFilesPublic", new StringContent(string.Empty));

        Assert.Equal(HttpStatusCode.NotFound, root.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, underApi.StatusCode);
    }

    [Fact]
    public async Task CatalogManage_ManagerPut_SelectsWizardRoute()
    {
        var client = CreateClientForRole(AppRoles.Manager);
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/v1/catalog/manage/tours/11111111-1111-1111-1111-111111111111/basics")
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
        };

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await ReadEchoAsync(response);
        Assert.Equal("catalog-wizard-route", echo.RouteId);
        Assert.Equal("/catalog/manage/tours/11111111-1111-1111-1111-111111111111/basics", echo.Path);
    }

    [Fact]
    public async Task CatalogManage_AdminDelete_SelectsWizardRoute()
    {
        var client = CreateClientForRole(AppRoles.Admin);

        var response = await client.DeleteAsync("/api/v1/catalog/manage/tours/11111111-1111-1111-1111-111111111111");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("catalog-wizard-route", (await ReadEchoAsync(response)).RouteId);
    }

    [Fact]
    public async Task CatalogManage_ClientPost_Returns403()
    {
        var client = CreateClientForRole(AppRoles.Client);

        var response = await client.PostAsync("/api/v1/catalog/manage/tours", new StringContent("{}"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CatalogManage_GuestGet_Returns401()
    {
        var client = CreateClient(withAuth: false);

        var response = await client.GetAsync("/api/v1/catalog/manage/tours");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SiteSettings_PublicGet_ProxiesToIdentity()
    {
        var client = CreateClient(withAuth: false);

        var response = await client.GetAsync("/api/v1/site-settings");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await ReadEchoAsync(response);
        Assert.Equal("site-settings-public-route", echo.RouteId);
        Assert.Equal("/identity/site-settings", echo.Path);
    }

    [Fact]
    public async Task SiteSettings_ManageWithoutJwt_Returns401()
    {
        var client = CreateClient(withAuth: false);

        var response = await client.GetAsync("/api/v1/site-settings/manage");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(AppRoles.Manager)]
    [InlineData(AppRoles.Client)]
    public async Task SiteSettings_ManageAsNonAdmin_Returns403(string role)
    {
        var client = CreateClientForRole(role);

        var read = await client.GetAsync("/api/v1/site-settings/manage");
        var write = await client.PutAsync("/api/v1/site-settings/manage", new StringContent("{}"));
        var audit = await client.GetAsync("/api/v1/site-settings/manage/audit");

        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, audit.StatusCode);
    }

    [Fact]
    public async Task SiteSettings_ManageAsManagerWithSiteSettingsRight_ProxiesToIdentity()
    {
        var client = CreateClientForRole(AppRoles.Manager, ManagerRights.SiteSettings);

        var read = await client.GetAsync("/api/v1/site-settings/manage");

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("/identity/site-settings/manage", (await ReadEchoAsync(read)).Path);
    }

    [Fact]
    public async Task SiteSettings_ManageAsAdmin_ProxiesToIdentity()
    {
        var client = CreateClientForRole(AppRoles.Admin);

        var read = await client.GetAsync("/api/v1/site-settings/manage");
        var audit = await client.GetAsync("/api/v1/site-settings/manage/audit");
        var write = await client.PutAsync(
            "/api/v1/site-settings/manage",
            new StringContent("{}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("/identity/site-settings/manage", (await ReadEchoAsync(read)).Path);
        Assert.Equal(HttpStatusCode.OK, audit.StatusCode);
        Assert.Equal("site-settings-admin-route", (await ReadEchoAsync(audit)).RouteId);
        Assert.Equal("/identity/site-settings/manage/audit", (await ReadEchoAsync(audit)).Path);
        Assert.Equal(HttpStatusCode.OK, write.StatusCode);
        Assert.Equal("/identity/site-settings/manage", (await ReadEchoAsync(write)).Path);
    }

    [Fact]
    public async Task AdminUsers_WithoutJwt_Returns401()
    {
        var client = CreateClient(withAuth: false);

        var response = await client.GetAsync("/api/v1/admin/users");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(AppRoles.Manager)]
    [InlineData(AppRoles.Client)]
    public async Task AdminUsers_AsNonAdmin_Returns403(string role)
    {
        var client = CreateClientForRole(role);
        var id = Guid.NewGuid();

        var list = await client.GetAsync("/api/v1/admin/users");
        var card = await client.GetAsync($"/api/v1/admin/users/{id}");
        var roleChange = await client.PutAsync(
            $"/api/v1/admin/users/{id}/role",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        var block = await client.PostAsync(
            $"/api/v1/admin/users/{id}/block",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        var unblock = await client.PostAsync($"/api/v1/admin/users/{id}/unblock", new StringContent(string.Empty));

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, card.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, roleChange.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, block.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, unblock.StatusCode);
    }

    [Theory]
    [InlineData(ManagerRights.ManageManagerRights)]
    [InlineData(ManagerRights.ManageStaff)]
    public async Task AdminUsers_AsManagerWithUsersRight_ProxiesToIdentity(string right)
    {
        var client = CreateClientForRole(AppRoles.Manager, right);

        var list = await client.GetAsync("/api/v1/admin/users");

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal("admin-users-route", (await ReadEchoAsync(list)).RouteId);
    }

    [Fact]
    public async Task AdminUsers_AsAdmin_ProxiesToIdentity()
    {
        var client = CreateClientForRole(AppRoles.Admin);
        var id = Guid.NewGuid();

        var list = await client.GetAsync("/api/v1/admin/users?q=ivan&role=Client&page=1");
        var card = await client.GetAsync($"/api/v1/admin/users/{id}");
        var roleChange = await client.PutAsync(
            $"/api/v1/admin/users/{id}/role",
            new StringContent("{\"role\":\"Manager\"}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal("admin-users-route", (await ReadEchoAsync(list)).RouteId);
        Assert.Equal("/identity/admin/users", (await ReadEchoAsync(list)).Path);
        Assert.Equal(HttpStatusCode.OK, card.StatusCode);
        Assert.Equal($"/identity/admin/users/{id}", (await ReadEchoAsync(card)).Path);
        Assert.Equal(HttpStatusCode.OK, roleChange.StatusCode);
        Assert.Equal($"/identity/admin/users/{id}/role", (await ReadEchoAsync(roleChange)).Path);
    }

    [Fact]
    public async Task ManagerCard_GuestGet_Returns401AndDoesNotReachIdentity()
    {
        var id = Guid.NewGuid();
        var client = CreateClient(withAuth: false);
        var before = _fixture.MockServer.RequestPaths.Count;

        var response = await client.GetAsync($"/api/v1/users/{id}/manager-card");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var added = _fixture.MockServer.RequestPaths.Skip(before);
        Assert.DoesNotContain(added, path => path.Contains("manager-card", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(AppRoles.Client)]
    [InlineData(AppRoles.Manager)]
    [InlineData(AppRoles.Admin)]
    public async Task ManagerCard_AuthenticatedGet_ProxiesToIdentity(string role)
    {
        var id = Guid.NewGuid();
        var route = Assert.Single(
            _fixture.Factory.Services.GetRequiredService<IProxyConfigProvider>().GetConfig().Routes,
            item => item.RouteId == "manager-card-route");
        Assert.Equal("identity-cluster", route.ClusterId);
        Assert.Equal("RequireAuthenticated", route.AuthorizationPolicy);

        var response = await CreateClientForRole(role).GetAsync($"/api/v1/users/{id}/manager-card");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await ReadEchoAsync(response);
        Assert.Equal("manager-card-route", echo.RouteId);
        Assert.Equal($"/identity/users/{id}/manager-card", echo.Path);
    }

    [Fact]
    public async Task ManagerCard_Post_DoesNotSelectRoute()
    {
        var id = Guid.NewGuid();
        var client = CreateClientForRole(AppRoles.Client);
        var before = _fixture.MockServer.RequestPaths.Count;

        var response = await client.PostAsync(
            $"/api/v1/users/{id}/manager-card",
            new StringContent("{}", Encoding.UTF8, "application/json"));

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("displayName", body, StringComparison.Ordinal);
        var added = _fixture.MockServer.RequestPaths.Skip(before);
        Assert.DoesNotContain(added, path => path.Contains("manager-card", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("abc")]
    public async Task ManagerCard_NonGuid_DoesNotSelectRoute(string segment)
    {
        var client = CreateClientForRole(AppRoles.Client);
        var before = _fixture.MockServer.RequestPaths.Count;

        var response = await client.GetAsync($"/api/v1/users/{segment}/manager-card");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("displayName", body, StringComparison.Ordinal);
        var added = _fixture.MockServer.RequestPaths.Skip(before);
        Assert.DoesNotContain(added, path => path.Contains("manager-card", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ManagerCard_Patch_ProxiesThroughAuthRouteWithoutTokenCookies()
    {
        var proxy = _fixture.Factory.Services.GetRequiredService<IProxyConfigProvider>().GetConfig();
        var cardRoutes = proxy.Routes.Where(route =>
            (route.Match.Path ?? string.Empty).Contains("manager-card", StringComparison.OrdinalIgnoreCase)
            || route.RouteId.Contains("manager-card", StringComparison.OrdinalIgnoreCase)).ToList();
        var cardRoute = Assert.Single(cardRoutes);
        Assert.Equal("manager-card-route", cardRoute.RouteId);
        Assert.Equal(new[] { "GET" }, cardRoute.Match.Methods);
        Assert.Contains(proxy.Routes, route => route.RouteId == "auth-route");

        var settings = _fixture.Factory.Services.GetRequiredService<IOptions<AuthRouteSettings>>().Value;
        Assert.DoesNotContain(
            settings.TokenResponsePaths,
            path => path.Contains("manager-card", StringComparison.OrdinalIgnoreCase));

        var id = Guid.NewGuid();
        var client = CreateClientForRole(AppRoles.Manager);
        var before = _fixture.MockServer.RequestPaths.Count;
        var rejected = await client.PatchAsync(
            $"/api/v1/users/{id}/manager-card",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.NotEqual(HttpStatusCode.OK, rejected.StatusCode);
        var rejectedBody = await rejected.Content.ReadAsStringAsync();
        Assert.DoesNotContain("displayName", rejectedBody, StringComparison.Ordinal);
        Assert.DoesNotContain(
            _fixture.MockServer.RequestPaths.Skip(before),
            path => path.Contains("manager-card", StringComparison.Ordinal));

        const string upstreamPath = "/identity/me/manager-card";
        const string card = """{"id":"3f1c2a0e-7b4d-4e1a-9c2f-6a8b0d1e2f30","displayName":"Анна Соколова","position":"Старший менеджер по турам","tourismSince":2013,"about":"Подбираю поездки под даты и состав.","tags":["Турция","Горнолыжные туры"]}""";
        string? seenRoute = null;
        _fixture.MockServer.Scripts[upstreamPath] = async context =>
        {
            seenRoute = context.Request.Headers[Helpers.SelectedRouteHeaderTransformProvider.HeaderName].ToString();
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(card);
        };
        try
        {
            var response = await client.PatchAsync(
                "/api/v1/auth/me/manager-card",
                new StringContent(card, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(card, await response.Content.ReadAsStringAsync());
            Assert.Equal("auth-route", seenRoute);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            Assert.DoesNotContain(
                response.Headers.Concat(response.Content.Headers),
                header => header.Key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(upstreamPath, _fixture.MockServer.RequestPaths);
        }
        finally
        {
            _fixture.MockServer.Scripts.TryRemove(upstreamPath, out _);
        }
    }

    [Fact]
    public async Task Tk13_TripPhotoRoutes_UseAuthRoute_AndManagerCardStaysGet()
    {
        var proxy = _fixture.Factory.Services.GetRequiredService<IProxyConfigProvider>().GetConfig();
        var cardRoute = Assert.Single(proxy.Routes, route => route.RouteId == "manager-card-route");
        Assert.Equal(new[] { "GET" }, cardRoute.Match.Methods);
        Assert.DoesNotContain(proxy.Routes, route =>
            route.RouteId.Contains("trip-photo", StringComparison.OrdinalIgnoreCase)
            || (route.Match.Path ?? string.Empty).Contains("trip-photo", StringComparison.OrdinalIgnoreCase));

        var client = CreateClientForRole(AppRoles.Manager);
        var photoId = Guid.Parse("6b1c2a0e-7b4d-4e1a-9c2f-6a8b0d1e2f31");
        var post = await client.PostAsync(
            "/api/v1/auth/me/manager-card/photos",
            new StringContent(string.Empty));
        var posted = await ReadEchoAsync(post);
        Assert.Equal("auth-route", posted.RouteId);
        Assert.Equal("/identity/me/manager-card/photos", posted.Path);

        var deleted = await ReadEchoAsync(await client.DeleteAsync($"/api/v1/auth/me/manager-card/photos/{photoId}"));
        Assert.Equal("auth-route", deleted.RouteId);
        Assert.Equal($"/identity/me/manager-card/photos/{photoId}", deleted.Path);

        var id = Guid.NewGuid();
        var before = _fixture.MockServer.RequestPaths.Count;
        var rejected = await client.PostAsync(
            $"/api/v1/users/{id}/manager-card",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.NotEqual(HttpStatusCode.OK, rejected.StatusCode);
        Assert.DoesNotContain(
            _fixture.MockServer.RequestPaths.Skip(before),
            path => path.Contains("manager-card", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ClientCards_UseManagerRoutes_AndDoNotPublishGetUserPhone()
    {
        var proxy = _fixture.Factory.Services.GetRequiredService<IProxyConfigProvider>().GetConfig();
        var list = proxy.Routes.Single(route => route.RouteId == "client-cards-list-route");
        var card = proxy.Routes.Single(route => route.RouteId == "client-cards-route");

        Assert.Equal(-1, list.Order);
        Assert.Equal(-1, card.Order);
        Assert.Equal("booking-cluster", list.ClusterId);
        Assert.Equal("booking-cluster", card.ClusterId);
        Assert.Equal("RequireManagerOrAdmin", list.AuthorizationPolicy);
        Assert.Equal("RequireManagerOrAdmin", card.AuthorizationPolicy);
        Assert.Equal("/api/v1/bookings/clients", list.Match.Path);
        Assert.Equal("/api/v1/bookings/clients/{**catch-all}", card.Match.Path);
        Assert.Equal(new[] { "GET", "POST", "PUT", "PATCH", "DELETE" }, list.Match.Methods);
        Assert.Equal(new[] { "GET", "POST", "PUT", "PATCH", "DELETE" }, card.Match.Methods);
        Assert.Contains(list.Transforms!, transform =>
            transform.TryGetValue("PathRemovePrefix", out var prefix) && prefix == "/api/v1");
        Assert.Contains(card.Transforms!, transform =>
            transform.TryGetValue("PathRemovePrefix", out var prefix) && prefix == "/api/v1");
        Assert.DoesNotContain(proxy.Routes, route =>
            (route.Match.Path ?? string.Empty).Contains("GetUserPhone", StringComparison.OrdinalIgnoreCase)
            || route.RouteId.Contains("GetUserPhone", StringComparison.OrdinalIgnoreCase));

        var id = "6b1c2a0e-7b4d-4e1a-9c2f-6a8b0d1e2f30";
        var guest = CreateClient(withAuth: false);
        var guestResponse = await guest.GetAsync("/api/v1/bookings/clients");
        Assert.Equal(HttpStatusCode.Unauthorized, guestResponse.StatusCode);
        var guestBody = await guestResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("displayName", guestBody, StringComparison.Ordinal);
        Assert.DoesNotContain("notes", guestBody, StringComparison.Ordinal);

        var client = CreateClientForRole(AppRoles.Client);
        var forbidden = await client.GetAsync($"/api/v1/bookings/clients/{id}");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var forbiddenBody = await forbidden.Content.ReadAsStringAsync();
        Assert.DoesNotContain("displayName", forbiddenBody, StringComparison.Ordinal);
        Assert.DoesNotContain("authorName", forbiddenBody, StringComparison.Ordinal);

        var beforeClient = _fixture.MockServer.RequestPaths.Count;
        var clientPost = await client.PostAsync(
            $"/api/v1/bookings/clients/{id}/notes",
            new StringContent("{\"text\":\"hello\"}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Forbidden, clientPost.StatusCode);
        Assert.Equal(beforeClient, _fixture.MockServer.RequestPaths.Count);

        var manager = CreateClientForRole(AppRoles.Manager);
        var listResponse = await manager.GetAsync("/api/v1/bookings/clients");
        var listEcho = await ReadEchoAsync(listResponse);
        Assert.Equal("client-cards-list-route", listEcho.RouteId);
        Assert.Equal("/bookings/clients", listEcho.Path);

        var cardResponse = await manager.GetAsync($"/api/v1/bookings/clients/{id}");
        var cardEcho = await ReadEchoAsync(cardResponse);
        Assert.Equal("client-cards-route", cardEcho.RouteId);
        Assert.Equal($"/bookings/clients/{id}", cardEcho.Path);

        var noteRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/bookings/clients/{id}/notes")
        {
            Content = new StringContent("{\"text\":\"hello\"}", Encoding.UTF8, "application/json")
        };
        var noteResponse = await manager.SendAsync(noteRequest);
        var noteEcho = await ReadEchoAsync(noteResponse);
        Assert.Equal("client-cards-route", noteEcho.RouteId);
        Assert.Equal($"/bookings/clients/{id}/notes", noteEcho.Path);
        Assert.DoesNotContain("phone", noteEcho.Path, StringComparison.OrdinalIgnoreCase);

        var put = await manager.PutAsync($"/api/v1/bookings/clients/{id}", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal("client-cards-route", (await ReadEchoAsync(put)).RouteId);
        var delete = await manager.DeleteAsync($"/api/v1/bookings/clients/{id}/notes");
        Assert.Equal("client-cards-route", (await ReadEchoAsync(delete)).RouteId);

        var bookingId = "b7c1c2a0-7b4d-4e1a-9c2f-6a8b0d1e2f31";
        var booking = await manager.GetAsync($"/api/v1/bookings/{bookingId}");
        var bookingEcho = await ReadEchoAsync(booking);
        Assert.Equal("bookings-route", bookingEcho.RouteId);
        Assert.Equal($"/bookings/{bookingId}", bookingEcho.Path);
    }

    [Fact]
    public async Task Supply_SearchAndActualizeAndStaff_UseExpectedRoutes()
    {
        var offerId = "6b1c2a0e-7b4d-4e1a-9c2f-6a8b0d1e2f30";
        var searchId = "7c2d3b1f-8c5e-4f2b-8d3a-7b9c1e2f3a41";

        var guest = CreateClient(withAuth: false);
        var search = await guest.PostAsJsonAsync("/api/v1/supply/searches", new { countryId = searchId });
        var searchEcho = await ReadEchoAsync(search);
        Assert.Equal("supply-public-route", searchEcho.RouteId);
        Assert.Equal("/supply/searches", searchEcho.Path);

        var poll = await guest.GetAsync($"/api/v1/supply/searches/{searchId}");
        var pollEcho = await ReadEchoAsync(poll);
        Assert.Equal("supply-public-route", pollEcho.RouteId);
        Assert.Equal($"/supply/searches/{searchId}", pollEcho.Path);

        var hotels = await guest.GetAsync("/api/v1/supply/hotels?countryId=" + searchId + "&departureCityId=" + offerId);
        var hotelsEcho = await ReadEchoAsync(hotels);
        Assert.Equal("supply-public-route", hotelsEcho.RouteId);
        Assert.Equal("/supply/hotels", hotelsEcho.Path);

        var hotel = await guest.GetAsync($"/api/v1/supply/hotels/{offerId}");
        var hotelEcho = await ReadEchoAsync(hotel);
        Assert.Equal("supply-public-route", hotelEcho.RouteId);
        Assert.Equal($"/supply/hotels/{offerId}", hotelEcho.Path);

        var anonymousActualize = await guest.PostAsync($"/api/v1/supply/offers/{offerId}/actualize", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousActualize.StatusCode);

        var client = CreateClient(withAuth: true);
        var actualize = await client.PostAsync($"/api/v1/supply/offers/{offerId}/actualize", null);
        var actualizeEcho = await ReadEchoAsync(actualize);
        Assert.Equal("supply-client-route", actualizeEcho.RouteId);
        Assert.Equal($"/supply/offers/{offerId}/actualize", actualizeEcho.Path);

        var clientStaff = await client.GetAsync($"/api/v1/supply/staff/offers/{offerId}");
        Assert.Equal(HttpStatusCode.Forbidden, clientStaff.StatusCode);

        var manager = CreateClientForRole(AppRoles.Manager);
        var staff = await manager.GetAsync($"/api/v1/supply/staff/offers/{offerId}");
        var staffEcho = await ReadEchoAsync(staff);
        Assert.Equal("supply-staff-route", staffEcho.RouteId);
        Assert.Equal($"/supply/staff/offers/{offerId}", staffEcho.Path);
    }

    [Fact]
    public async Task HealthReady_Returns200_WithMockBackend()
    {
        // Arrange
        var client = CreateClient(withAuth: false);

        // Act
        var response = await client.GetAsync("/health/ready");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
