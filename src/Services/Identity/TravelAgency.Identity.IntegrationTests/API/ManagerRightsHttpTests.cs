using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Infrastructure.Persistence;
using TravelAgency.Identity.Infrastructure.Services;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.IntegrationTests.API;

public class ManagerRightsHttpTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private const string Password = "Password1";
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public ManagerRightsHttpTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.ManagerRights.RemoveRange(db.ManagerRights);
        db.Users.RemoveRange(db.Users);
        db.RefreshTokens.RemoveRange(db.RefreshTokens);
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Login_Admin_PutsAllNineRightsInToken_AndMeReturnsTheSameSnapshot()
    {
        var admin = await SeedAsync("admin-rights@example.com", UserRole.Admin);

        var tokens = await LoginAsync(admin.Email);
        RightsOf(tokens.AccessToken).Should().Equal(ManagerRights.All);

        var me = await GetMeAsync(tokens.AccessToken);
        me.Rights.Should().Equal(ManagerRights.All);
        me.Role.Should().Be("Admin");
    }

    [Fact]
    public async Task Login_Client_PutsEmptyRights_AndMeReturnsEmpty()
    {
        var client = await SeedAsync("client-rights@example.com", UserRole.Client);

        var tokens = await LoginAsync(client.Email);
        RightsOf(tokens.AccessToken).Should().BeEmpty();

        var me = await GetMeAsync(tokens.AccessToken);
        me.Rights.Should().BeEmpty();
    }

    [Fact]
    public async Task Login_Manager_PutsStoredCodes_AndMeMatchesTokenEvenIfDatabaseChanges()
    {
        var manager = await SeedAsync("manager-rights@example.com", UserRole.Manager);
        await SeedRightsAsync(manager.Id, ManagerRights.ExistingManagers, showcaseGrant: true);

        var tokens = await LoginAsync(manager.Email);
        RightsOf(tokens.AccessToken).Should().Equal(ManagerRights.ExistingManagers);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var row = await db.ManagerRights.SingleAsync(item => item.UserId == manager.Id);
            row.ReplaceCodes([ManagerRights.SiteSettings]);
            await db.SaveChangesAsync();
        }

        var me = await GetMeAsync(tokens.AccessToken);
        me.Rights.Should().Equal(ManagerRights.ExistingManagers);

        var refreshed = await _client.PostAsJsonAsync("/identity/refresh", new { refreshToken = tokens.RefreshToken });
        refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
        var next = await refreshed.Content.ReadFromJsonAsync<AuthTokensDto>();
        RightsOf(next!.AccessToken).Should().Equal(ManagerRights.SiteSettings);

        var meAfterRefresh = await GetMeAsync(next.AccessToken);
        meAfterRefresh.Rights.Should().Equal(ManagerRights.SiteSettings);
    }

    [Fact]
    public async Task ChangeRole_ToManager_CreatesEmptyRow_AndLeavingManagerDeletesIt()
    {
        var admin = await SeedAsync("admin-role-rights@example.com", UserRole.Admin);
        var client = await SeedAsync("client-role-rights@example.com", UserRole.Client);
        var adminToken = Jwt(admin.Id, admin.Email, "Admin");

        var promoted = await SendAsync(
            HttpMethod.Put,
            $"/identity/admin/users/{client.Id}/role",
            adminToken,
            new { role = "Manager" });
        promoted.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var row = await db.ManagerRights.AsNoTracking().SingleAsync(item => item.UserId == client.Id);
            row.ReadCodes().Should().BeEmpty();
            row.ShowcaseGrant.Should().BeFalse();
        }

        var login = await LoginAsync(client.Email);
        RightsOf(login.AccessToken).Should().BeEmpty();
        (await GetMeAsync(login.AccessToken)).Rights.Should().BeEmpty();

        var demoted = await SendAsync(
            HttpMethod.Put,
            $"/identity/admin/users/{client.Id}/role",
            adminToken,
            new { role = "Client" });
        demoted.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            (await db.ManagerRights.CountAsync(item => item.UserId == client.Id)).Should().Be(0);
        }
    }

    [Fact]
    public async Task Block_DoesNotRemoveManagerRightsRow()
    {
        var admin = await SeedAsync("admin-block-rights@example.com", UserRole.Admin);
        var manager = await SeedAsync("manager-block-rights@example.com", UserRole.Manager);
        await SeedRightsAsync(manager.Id, ManagerRights.ExistingManagers, showcaseGrant: true);

        var blocked = await SendAsync(
            HttpMethod.Post,
            $"/identity/admin/users/{manager.Id}/block",
            Jwt(admin.Id, admin.Email, "Admin"),
            new { reason = "проверка" });
        blocked.StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var row = await db.ManagerRights.AsNoTracking().SingleAsync(item => item.UserId == manager.Id);
        row.ReadCodes().Should().Equal(ManagerRights.ExistingManagers);
        row.ShowcaseGrant.Should().BeTrue();
    }

    private async Task<User> SeedAsync(string email, UserRole role)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var user = User.Create(email, new PasswordHasherService().Hash(Password), "Test", "User", null, role);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task SeedRightsAsync(Guid userId, IReadOnlyList<string> codes, bool showcaseGrant)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        db.ManagerRights.Add(ManagerRightsGrant.Create(userId, codes, showcaseGrant));
        await db.SaveChangesAsync();
    }

    private async Task<AuthTokensDto> LoginAsync(string email)
    {
        var response = await _client.PostAsJsonAsync("/identity/login", new { email, password = Password });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var tokens = await response.Content.ReadFromJsonAsync<AuthTokensDto>();
        tokens.Should().NotBeNull();
        return tokens!;
    }

    private async Task<UserProfileDto> GetMeAsync(string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/identity/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var profile = await response.Content.ReadFromJsonAsync<UserProfileDto>();
        profile.Should().NotBeNull();
        return profile!;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string jwt, object? body)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    private static IReadOnlyList<string> RightsOf(string accessToken)
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        var values = jwt.Claims.Where(claim => claim.Type == ManagerRights.ClaimType).Select(claim => claim.Value);
        return ManagerRights.ParseClaimValues(values);
    }

    private static string Jwt(Guid userId, string email, string role)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, email),
            new Claim(ClaimTypes.Role, role),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("TestSigningKeyWithAtLeast32CharactersForHMAC"));
        var token = new JwtSecurityToken(
            issuer: "TestIssuer",
            audience: "TestAudience",
            claims: claims,
            expires: new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
