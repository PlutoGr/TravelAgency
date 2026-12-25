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

public class RightsManagementHttpTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private const string SigningKey = "TestSigningKeyWithAtLeast32CharactersForHMAC";
    private const string Issuer = "TestIssuer";
    private const string Audience = "TestAudience";
    private const string Password = "Password1";

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public RightsManagementHttpTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await db.Database.EnsureCreatedAsync();
        await ResetAsync(db);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task PutRights_DelegationViolation_RejectsWholeSave_AndLeavesDatabaseUnchanged()
    {
        var senior = await SeedManagerAsync("senior-delegate@example.com", ManagerRights.SeniorManager);
        var otherSenior = await SeedManagerAsync("other-senior@example.com", ManagerRights.SeniorManager);
        var ordinary = await SeedManagerAsync("ordinary-delegate@example.com", [ManagerRights.TakeQueue]);
        var admin = await SeedAsync("admin-delegate@example.com", UserRole.Admin);

        var beyondOwn = await PutRightsAsync(
            senior,
            ordinary.Id,
            [ManagerRights.TakeQueue, ManagerRights.Showcase]);
        beyondOwn.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var changeSenior = await PutRightsAsync(
            senior,
            otherSenior.Id,
            [ManagerRights.TakeQueue]);
        changeSenior.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var changeSelf = await PutRightsAsync(
            senior,
            senior.Id,
            [ManagerRights.TakeQueue]);
        changeSelf.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var grantRight7 = await PutRightsAsync(
            senior,
            ordinary.Id,
            [ManagerRights.TakeQueue, ManagerRights.ManageManagerRights]);
        grantRight7.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var adminSelf = await PutRightsAsync(admin, admin.Id, [ManagerRights.TakeQueue]);
        adminSelf.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await CodesAsync(db, ordinary.Id)).Should().Equal(ManagerRights.TakeQueue);
        (await CodesAsync(db, otherSenior.Id)).Should().Equal(ManagerRights.SeniorManager);
        (await CodesAsync(db, senior.Id)).Should().Equal(ManagerRights.SeniorManager);
        (await db.UserAdminAudits.CountAsync(row => row.Action == UserAdminAudit.ActionRightsChanged))
            .Should().Be(0);
        (await db.Users.AsNoTracking().SingleAsync(user => user.Id == ordinary.Id)).SessionVersion.Should().Be(0);
    }

    [Fact]
    public async Task PutRights_RevokeAtLeastOne_RevokesSession_GrantOnlyDoesNot()
    {
        var admin = await SeedAsync("admin-session@example.com", UserRole.Admin);
        var manager = await SeedManagerAsync(
            "manager-session@example.com",
            [ManagerRights.OthersClients, ManagerRights.TakeQueue]);

        var login = await LoginAsync(manager.Email);
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var tokens = await login.Content.ReadFromJsonAsync<AuthTokensDto>();

        var grant = await PutRightsAsync(
            admin,
            manager.Id,
            [ManagerRights.OthersClients, ManagerRights.TakeQueue, ManagerRights.ForeignPhones]);
        grant.StatusCode.Should().Be(HttpStatusCode.OK);

        var meAfterGrant = await SendBearerAsync(HttpMethod.Get, "/identity/me", tokens!.AccessToken);
        meAfterGrant.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshAfterGrant = await _client.PostAsJsonAsync(
            "/identity/refresh",
            new { refreshToken = tokens.RefreshToken });
        refreshAfterGrant.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshed = await refreshAfterGrant.Content.ReadFromJsonAsync<AuthTokensDto>();

        var revoke = await PutRightsAsync(
            admin,
            manager.Id,
            [ManagerRights.OthersClients, ManagerRights.ForeignPhones]);
        revoke.StatusCode.Should().Be(HttpStatusCode.OK);

        var meAfterRevoke = await SendBearerAsync(HttpMethod.Get, "/identity/me", refreshed!.AccessToken);
        meAfterRevoke.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var refreshAfterRevoke = await _client.PostAsJsonAsync(
            "/identity/refresh",
            new { refreshToken = refreshed.RefreshToken });
        refreshAfterRevoke.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await db.Users.AsNoTracking().SingleAsync(user => user.Id == manager.Id)).SessionVersion.Should().Be(1);
        (await CodesAsync(db, manager.Id)).Should().Equal(ManagerRights.OthersClients, ManagerRights.ForeignPhones);
    }

    [Fact]
    public async Task PutRights_MixedGrantAndRevoke_CountsAsRevoke_AndWritesOneAuditRow()
    {
        var admin = await SeedAsync("admin-mixed@example.com", UserRole.Admin);
        var manager = await SeedManagerAsync("manager-mixed@example.com", [ManagerRights.TakeQueue]);
        var login = await LoginAsync(manager.Email);
        var tokens = await login.Content.ReadFromJsonAsync<AuthTokensDto>();

        var mixed = await PutRightsAsync(
            admin,
            manager.Id,
            [ManagerRights.ForeignPhones]);
        mixed.StatusCode.Should().Be(HttpStatusCode.OK);

        var me = await SendBearerAsync(HttpMethod.Get, "/identity/me", tokens!.AccessToken);
        me.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var audits = await db.UserAdminAudits.AsNoTracking()
            .Where(row => row.TargetUserId == manager.Id)
            .ToListAsync();
        audits.Should().ContainSingle();
        audits[0].Action.Should().Be(UserAdminAudit.ActionRightsChanged);
        audits[0].ActorUserId.Should().Be(admin.Id);
        audits[0].ReadGrantedRights().Should().Equal(ManagerRights.ForeignPhones);
        audits[0].ReadRevokedRights().Should().Equal(ManagerRights.TakeQueue);
        (await CodesAsync(db, manager.Id)).Should().Equal(ManagerRights.ForeignPhones);
    }

    [Fact]
    public async Task PutRights_UnknownCode_RejectsWholeSave()
    {
        var admin = await SeedAsync("admin-unknown@example.com", UserRole.Admin);
        var manager = await SeedManagerAsync("manager-unknown@example.com", [ManagerRights.TakeQueue]);

        var response = await PutRightsAsync(admin, manager.Id, [ManagerRights.TakeQueue, "not-a-right"]);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await CodesAsync(db, manager.Id)).Should().Equal(ManagerRights.TakeQueue);
        (await db.UserAdminAudits.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task List_IncludesRightsCountSeniorAndEmptyFlags_AndSeniorFilter()
    {
        var admin = await SeedAsync("admin-list-rights@example.com", UserRole.Admin);
        var senior = await SeedManagerAsync("senior-list@example.com", ManagerRights.SeniorManager, firstName: "Главный");
        var empty = await SeedManagerAsync("empty-list@example.com", [], firstName: "Пустой");
        await SeedManagerAsync("ordinary-list@example.com", ManagerRights.ExistingManagers, firstName: "Обычный");

        var list = await SendAsync(HttpMethod.Get, "/identity/admin/users?role=Manager", admin);
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await list.Content.ReadFromJsonAsync<AdminUserListDto>();
        body!.Items.Should().Contain(item => item.Id == senior.Id && item.IsSenior && item.RightsCount == 5 && !item.HasNoRights);
        body.Items.Should().Contain(item => item.Id == empty.Id && item.HasNoRights && item.RightsCount == 0 && !item.IsSenior);

        var seniors = await SendAsync(HttpMethod.Get, "/identity/admin/users?senior=true", admin);
        var seniorBody = await seniors.Content.ReadFromJsonAsync<AdminUserListDto>();
        seniorBody!.Items.Should().ContainSingle(item => item.Id == senior.Id);
        seniorBody.Items.Should().OnlyContain(item => item.IsSenior);
    }

    [Fact]
    public async Task SeniorManager_SeesManagersOnly_AndHidesAuditOnSeniorAndSelf()
    {
        var senior = await SeedManagerAsync("senior-view@example.com", ManagerRights.SeniorManager);
        var ordinary = await SeedManagerAsync("ordinary-view@example.com", [ManagerRights.TakeQueue]);
        var otherSenior = await SeedManagerAsync("other-senior-view@example.com", ManagerRights.SeniorManager);
        var client = await SeedAsync("client-view@example.com", UserRole.Client);
        var admin = await SeedAsync("admin-view@example.com", UserRole.Admin);

        var grant = await PutRightsAsync(admin, ordinary.Id, [ManagerRights.TakeQueue, ManagerRights.ForeignPhones]);
        grant.StatusCode.Should().Be(HttpStatusCode.OK);

        var list = await SendAsync(HttpMethod.Get, "/identity/admin/users", senior);
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await list.Content.ReadFromJsonAsync<AdminUserListDto>();
        body!.Items.Should().OnlyContain(item => item.Role == AppRoles.Manager);
        body.Items.Select(item => item.Id).Should().Contain([senior.Id, ordinary.Id, otherSenior.Id]);
        body.Items.Select(item => item.Id).Should().NotContain([client.Id, admin.Id]);

        var ordinaryCard = await SendAsync(HttpMethod.Get, $"/identity/admin/users/{ordinary.Id}", senior);
        ordinaryCard.StatusCode.Should().Be(HttpStatusCode.OK);
        var ordinaryDetails = await ordinaryCard.Content.ReadFromJsonAsync<AdminUserDetailsDto>();
        ordinaryDetails!.User.Rights.Should().Equal(ManagerRights.ForeignPhones, ManagerRights.TakeQueue);
        ordinaryDetails.Audit.Should().ContainSingle(item => item.Action == UserAdminAudit.ActionRightsChanged);

        var seniorCard = await SendAsync(HttpMethod.Get, $"/identity/admin/users/{otherSenior.Id}", senior);
        seniorCard.StatusCode.Should().Be(HttpStatusCode.OK);
        var seniorDetails = await seniorCard.Content.ReadFromJsonAsync<AdminUserDetailsDto>();
        seniorDetails!.Audit.Should().BeEmpty();

        var selfCard = await SendAsync(HttpMethod.Get, $"/identity/admin/users/{senior.Id}", senior);
        var selfDetails = await selfCard.Content.ReadFromJsonAsync<AdminUserDetailsDto>();
        selfDetails!.Audit.Should().BeEmpty();

        var clientCard = await SendAsync(HttpMethod.Get, $"/identity/admin/users/{client.Id}", senior);
        clientCard.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task StaffRight_CanPromoteClientAndBlockOrdinaryManager_ButNotSeniorOrAdmin_AndCannotPutRights()
    {
        var staff = await SeedManagerAsync("staff-right@example.com", [ManagerRights.ManageStaff]);
        var client = await SeedAsync("client-staff@example.com", UserRole.Client);
        var ordinary = await SeedManagerAsync("ordinary-staff@example.com", [ManagerRights.TakeQueue]);
        var senior = await SeedManagerAsync("senior-staff@example.com", ManagerRights.SeniorManager);
        var admin = await SeedAsync("admin-staff@example.com", UserRole.Admin);

        var promote = await SendAsync(
            HttpMethod.Put,
            $"/identity/admin/users/{client.Id}/role",
            staff,
            new { role = "Manager" });
        promote.StatusCode.Should().Be(HttpStatusCode.OK);

        var block = await SendAsync(
            HttpMethod.Post,
            $"/identity/admin/users/{ordinary.Id}/block",
            staff,
            new { reason = "проверка" });
        block.StatusCode.Should().Be(HttpStatusCode.OK);

        var blockedClient = await SeedAsync("client-block-staff@example.com", UserRole.Client);
        var blockClient = await SendAsync(
            HttpMethod.Post,
            $"/identity/admin/users/{blockedClient.Id}/block",
            staff,
            new { reason = "проверка" });
        blockClient.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var unblockClient = await SendAsync(
            HttpMethod.Post,
            $"/identity/admin/users/{blockedClient.Id}/unblock",
            staff);
        unblockClient.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var blockSenior = await SendAsync(
            HttpMethod.Post,
            $"/identity/admin/users/{senior.Id}/block",
            staff,
            new { reason = "проверка" });
        blockSenior.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var demoteAdmin = await SendAsync(
            HttpMethod.Put,
            $"/identity/admin/users/{admin.Id}/role",
            staff,
            new { role = "Manager" });
        demoteAdmin.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var rights = await PutRightsAsync(staff, ordinary.Id, []);
        rights.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await db.Users.AsNoTracking().SingleAsync(user => user.Id == senior.Id)).IsBlocked.Should().BeFalse();
        (await db.Users.AsNoTracking().SingleAsync(user => user.Id == blockedClient.Id)).IsBlocked.Should().BeFalse();
        (await db.Users.AsNoTracking().SingleAsync(user => user.Id == admin.Id)).Role.Should().Be(UserRole.Admin);
        (await CodesAsync(db, ordinary.Id)).Should().Equal(ManagerRights.TakeQueue);
    }

    [Fact]
    public async Task ActorRights_AreRereadFromDatabase_StaleTokenDoesNotKeepRevokedRight()
    {
        var senior = await SeedManagerAsync("senior-stale@example.com", ManagerRights.SeniorManager);
        var ordinary = await SeedManagerAsync("ordinary-stale@example.com", [ManagerRights.TakeQueue]);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var row = await db.ManagerRights.SingleAsync(item => item.UserId == senior.Id);
            row.ReplaceCodes([ManagerRights.TakeQueue]);
            await db.SaveChangesAsync();
        }

        var stale = await SendWithRightsAsync(
            HttpMethod.Put,
            $"/identity/admin/users/{ordinary.Id}/rights",
            senior,
            ManagerRights.SeniorManager,
            new { rights = Array.Empty<string>() });
        stale.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var check = _factory.Services.CreateScope();
        var read = check.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await CodesAsync(read, ordinary.Id)).Should().Equal(ManagerRights.TakeQueue);
    }

    [Fact]
    public async Task SiteSettings_ManagerWithSiteSettingsRight_CanRead_WithoutRight_Returns403()
    {
        var allowed = await SeedManagerAsync("settings-ok@example.com", [ManagerRights.SiteSettings]);
        var denied = await SeedManagerAsync("settings-no@example.com", [ManagerRights.TakeQueue]);

        var ok = await SendAsync(HttpMethod.Get, "/identity/site-settings/manage", allowed);
        ok.StatusCode.Should().Be(HttpStatusCode.OK);

        var forbidden = await SendAsync(HttpMethod.Get, "/identity/site-settings/manage", denied);
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SeniorWithoutStaffRight_CannotLearnHiddenUsersThroughRoleOrBlock()
    {
        var senior = await SeedManagerAsync("senior-idor@example.com", ManagerRights.SeniorManager);
        var client = await SeedAsync("client-idor@example.com", UserRole.Client);

        var sameRole = await SendAsync(
            HttpMethod.Put,
            $"/identity/admin/users/{client.Id}/role",
            senior,
            new { role = "Client" });
        sameRole.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var block = await SendAsync(
            HttpMethod.Post,
            $"/identity/admin/users/{client.Id}/block",
            senior,
            new { reason = "проверка" });
        block.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PutRights_CreatesMissingRow_AndStoresCodes()
    {
        var admin = await SeedAsync("admin-missing-row@example.com", UserRole.Admin);
        var manager = await SeedAsync("manager-missing-row@example.com", UserRole.Manager);

        var saved = await PutRightsAsync(admin, manager.Id, [ManagerRights.TakeQueue]);
        saved.StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await CodesAsync(db, manager.Id)).Should().Equal(ManagerRights.TakeQueue);
    }

    [Fact]
    public async Task PutRights_WithoutToken_Returns401_OrdinaryManager_Returns403()
    {
        var ordinary = await SeedManagerAsync("ordinary-auth@example.com", [ManagerRights.TakeQueue]);
        var target = await SeedManagerAsync("target-auth@example.com", []);

        var guest = await _client.PutAsJsonAsync(
            $"/identity/admin/users/{target.Id}/rights",
            new { rights = Array.Empty<string>() });
        guest.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var manager = await PutRightsAsync(ordinary, target.Id, [ManagerRights.TakeQueue]);
        manager.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private async Task<HttpResponseMessage> PutRightsAsync(User actor, Guid targetId, IReadOnlyList<string> rights) =>
        await SendAsync(HttpMethod.Put, $"/identity/admin/users/{targetId}/rights", actor, new { rights });

    private async Task<HttpResponseMessage> LoginAsync(string email) =>
        await _client.PostAsJsonAsync("/identity/login", new { email, password = Password });

    private async Task<HttpResponseMessage> SendBearerAsync(HttpMethod method, string url, string accessToken)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, User actor, object? body = null) =>
        await SendWithRightsAsync(method, url, actor, RightsForToken(actor), body);

    private async Task<HttpResponseMessage> SendWithRightsAsync(
        HttpMethod method,
        string url,
        User actor,
        IReadOnlyList<string> rights,
        object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(actor, rights));
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    private string Token(User actor, IReadOnlyList<string> rights)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, actor.Id.ToString()),
            new(ClaimTypes.Role, actor.Role.ToRoleString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        foreach (var code in rights)
            claims.Add(new Claim(ManagerRights.ClaimType, code));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey));
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            expires: new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private IReadOnlyList<string> RightsForToken(User actor)
    {
        if (actor.Role == UserRole.Admin)
            return ManagerRights.All;
        if (actor.Role != UserRole.Manager)
            return [];

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var row = db.ManagerRights.AsNoTracking().FirstOrDefault(item => item.UserId == actor.Id);
        return row is null ? [] : ManagerRights.Normalize(row.ReadCodes());
    }

    private async Task<User> SeedAsync(
        string email,
        UserRole role,
        string firstName = "Имя",
        string lastName = "Фамилия")
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var user = User.Create(email, new PasswordHasherService().Hash(Password), firstName, lastName, null, role);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<User> SeedManagerAsync(
        string email,
        IReadOnlyList<string> codes,
        string firstName = "Имя")
    {
        var user = await SeedAsync(email, UserRole.Manager, firstName);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        db.ManagerRights.Add(ManagerRightsGrant.Create(user.Id, codes, showcaseGrant: false));
        await db.SaveChangesAsync();
        return user;
    }

    private static async Task<IReadOnlyList<string>> CodesAsync(IdentityDbContext db, Guid userId)
    {
        var row = await db.ManagerRights.AsNoTracking().SingleAsync(item => item.UserId == userId);
        return ManagerRights.Normalize(row.ReadCodes());
    }

    private static async Task ResetAsync(IdentityDbContext db)
    {
        db.UserAdminAudits.RemoveRange(await db.UserAdminAudits.ToListAsync());
        db.ManagerRights.RemoveRange(await db.ManagerRights.ToListAsync());
        db.RefreshTokens.RemoveRange(await db.RefreshTokens.ToListAsync());
        db.Users.RemoveRange(await db.Users.ToListAsync());
        var settings = await db.SiteSettings.SingleOrDefaultAsync();
        if (settings is null)
            db.SiteSettings.Add(SiteSettings.CreateDefault(SiteSettings.SeedUpdatedAt));
        await db.SaveChangesAsync();
    }
}
