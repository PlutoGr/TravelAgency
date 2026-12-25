using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Shared.Contracts.Authorization;
using TravelAgency.Shared.Infrastructure.Extensions;

namespace TravelAgency.Shared.Infrastructure.Tests.Authorization;

public class RightsRoutePolicyTests
{
    [Theory]
    [InlineData(AppRoles.Admin, null, true)]
    [InlineData(AppRoles.Manager, ManagerRights.SiteSettings, true)]
    [InlineData(AppRoles.Manager, ManagerRights.TakeQueue, false)]
    [InlineData(AppRoles.Client, ManagerRights.SiteSettings, false)]
    public async Task SiteSettingsPolicy_AllowsAdminOrSiteSettingsClaim(string role, string? right, bool allowed)
    {
        var result = await AuthorizeAsync(AuthPolicies.RequireSiteSettings, role, right);
        result.Succeeded.Should().Be(allowed);
    }

    [Theory]
    [InlineData(AppRoles.Admin, null, true)]
    [InlineData(AppRoles.Manager, ManagerRights.ManageManagerRights, true)]
    [InlineData(AppRoles.Manager, ManagerRights.ManageStaff, true)]
    [InlineData(AppRoles.Manager, ManagerRights.TakeQueue, false)]
    [InlineData(AppRoles.Client, ManagerRights.ManageStaff, false)]
    public async Task AdminUsersPolicy_AllowsAdminOrRights7Or8(string role, string? right, bool allowed)
    {
        var result = await AuthorizeAsync(AuthPolicies.RequireAdminUsers, role, right);
        result.Succeeded.Should().Be(allowed);
    }

    private static async Task<AuthorizationResult> AuthorizeAsync(string policy, string role, string? right)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorizationBuilder().AddRoleHierarchyPolicies();
        await using var provider = services.BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthorizationService>();
        return await auth.AuthorizeAsync(Principal(role, right), policy);
    }

    private static ClaimsPrincipal Principal(string role, string? right)
    {
        var claims = new List<Claim> { new(ClaimTypes.Role, role) };
        if (!string.IsNullOrWhiteSpace(right))
            claims.Add(new Claim(ManagerRights.ClaimType, right));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "Test"));
    }
}
