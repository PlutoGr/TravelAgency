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
using TravelAgency.Identity.Application.Features.Admin;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Infrastructure.Persistence;
using TravelAgency.Identity.Infrastructure.Services;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.IntegrationTests.API;

public class ReturnToQueueHttpTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private const string SigningKey = "TestSigningKeyWithAtLeast32CharactersForHMAC";
    private const string Issuer = "TestIssuer";
    private const string Audience = "TestAudience";
    private const string Password = "Password1";

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public ReturnToQueueHttpTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.UserAdminAudits.RemoveRange(await db.UserAdminAudits.ToListAsync());
        db.ManagerRights.RemoveRange(await db.ManagerRights.ToListAsync());
        db.RefreshTokens.RemoveRange(await db.RefreshTokens.ToListAsync());
        db.Users.RemoveRange(await db.Users.ToListAsync());
        await db.SaveChangesAsync();
        _factory.BookingQueue.Reset();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task DemoteAndBlockManager_WriteReturnedCount_AndKeepRoleWhenBookingIsDown()
    {
        var admin = await SeedAsync("admin-return@example.com", UserRole.Admin);
        var manager = await SeedManagerAsync("manager-return-http@example.com", [ManagerRights.TakeQueue]);
        _factory.BookingQueue.ReturnCount = 3;
        _factory.BookingQueue.UnfinishedByManager = 3;

        var count = await SendAsync(HttpMethod.Get, $"/identity/admin/users/{manager.Id}/unfinished-bookings", admin);
        count.StatusCode.Should().Be(HttpStatusCode.OK);
        (await count.Content.ReadFromJsonAsync<UnfinishedBookingsCountDto>())!.Count.Should().Be(3);

        var demoted = await SendAsync(
            HttpMethod.Put,
            $"/identity/admin/users/{manager.Id}/role",
            admin,
            new { role = "Client" });
        demoted.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var audits = await db.UserAdminAudits.AsNoTracking()
                .Where(row => row.TargetUserId == manager.Id)
                .ToListAsync();
            audits.Should().Contain(row =>
                row.Action == UserAdminAudit.ActionBookingsReturnedToQueue
                && row.Reason == "возвращено в очередь: 3 заявок");
            (await db.Users.AsNoTracking().SingleAsync(user => user.Id == manager.Id))
                .PendingReturnOperationId.Should().BeNull();
        }

        var other = await SeedManagerAsync("manager-block-http@example.com", [ManagerRights.ManageForeignBookings]);
        _factory.BookingQueue.Available = false;
        var blocked = await SendAsync(
            HttpMethod.Post,
            $"/identity/admin/users/{other.Id}/block",
            admin,
            new { reason = "проверка" });
        blocked.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var stored = await db.Users.AsNoTracking().SingleAsync(user => user.Id == other.Id);
            stored.IsBlocked.Should().BeFalse();
            stored.Role.Should().Be(UserRole.Manager);
        }
    }

    [Fact]
    public async Task RepeatWithSamePendingOperation_DoesNotReturnTwice()
    {
        var admin = await SeedAsync("admin-retry@example.com", UserRole.Admin);
        var manager = await SeedManagerAsync("manager-retry-http@example.com", []);
        _factory.BookingQueue.ReturnCount = 2;
        _factory.BookingQueue.Available = false;

        var first = await SendAsync(
            HttpMethod.Put,
            $"/identity/admin/users/{manager.Id}/role",
            admin,
            new { role = "Client" });
        first.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        Guid pending;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var stored = await db.Users.AsNoTracking().SingleAsync(user => user.Id == manager.Id);
            stored.Role.Should().Be(UserRole.Manager);
            stored.PendingReturnOperationId.Should().NotBeNull();
            pending = stored.PendingReturnOperationId!.Value;
        }

        _factory.BookingQueue.Available = true;
        var second = await SendAsync(
            HttpMethod.Put,
            $"/identity/admin/users/{manager.Id}/role",
            admin,
            new { role = "Client" });
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        _factory.BookingQueue.Returns.Select(item => item.OperationId).Should().Equal(pending, pending);
    }

    [Fact]
    public async Task AdminList_QueueHint_UsesOnlyTakeQueue_AndHidesWhenBookingIsDown()
    {
        var admin = await SeedAsync("admin-hint@example.com", UserRole.Admin);
        await SeedManagerAsync("manager-right4@example.com", [ManagerRights.ManageForeignBookings]);
        _factory.BookingQueue.UnfinishedQueue = 2;

        var withoutTakeQueue = await SendAsync(HttpMethod.Get, "/identity/admin/users", admin);
        var withoutBody = await withoutTakeQueue.Content.ReadFromJsonAsync<AdminUserListDto>();
        withoutBody!.QueueWithoutHandler.Should().BeTrue();

        await SeedManagerAsync("manager-right3@example.com", [ManagerRights.TakeQueue]);
        var withTakeQueue = await SendAsync(HttpMethod.Get, "/identity/admin/users", admin);
        var withBody = await withTakeQueue.Content.ReadFromJsonAsync<AdminUserListDto>();
        withBody!.QueueWithoutHandler.Should().BeFalse();

        var staff = await SeedManagerAsync("staff-hint@example.com", [ManagerRights.ManageStaff]);
        var staffList = await SendAsync(HttpMethod.Get, "/identity/admin/users", staff);
        var staffBody = await staffList.Content.ReadFromJsonAsync<AdminUserListDto>();
        staffBody!.QueueWithoutHandler.Should().BeNull();

        _factory.BookingQueue.Available = false;
        var down = await SendAsync(HttpMethod.Get, "/identity/admin/users", admin);
        down.StatusCode.Should().Be(HttpStatusCode.OK);
        var downBody = await down.Content.ReadFromJsonAsync<AdminUserListDto>();
        downBody!.QueueWithoutHandler.Should().BeNull();
        downBody.Items.Should().NotBeEmpty();
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, User actor, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(actor));
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    private string Token(User actor)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, actor.Id.ToString()),
            new(ClaimTypes.Role, actor.Role.ToRoleString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        if (actor.Role == UserRole.Admin)
        {
            foreach (var code in ManagerRights.All)
                claims.Add(new Claim(ManagerRights.ClaimType, code));
        }
        else if (actor.Role == UserRole.Manager)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var row = db.ManagerRights.AsNoTracking().FirstOrDefault(item => item.UserId == actor.Id);
            foreach (var code in row is null ? [] : ManagerRights.Normalize(row.ReadCodes()))
                claims.Add(new Claim(ManagerRights.ClaimType, code));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey));
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            expires: new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private async Task<User> SeedAsync(string email, UserRole role)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var user = User.Create(email, new PasswordHasherService().Hash(Password), "Имя", "Фамилия", null, role);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<User> SeedManagerAsync(string email, IReadOnlyList<string> codes)
    {
        var user = await SeedAsync(email, UserRole.Manager);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        db.ManagerRights.Add(ManagerRightsGrant.Create(user.Id, codes, showcaseGrant: false));
        await db.SaveChangesAsync();
        return user;
    }
}
