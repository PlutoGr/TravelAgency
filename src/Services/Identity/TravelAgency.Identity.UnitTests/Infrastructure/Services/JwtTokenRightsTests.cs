using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using TravelAgency.Identity.Application.Settings;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Identity.Infrastructure.Services;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.UnitTests.Infrastructure.Services;

public class JwtTokenRightsTests
{
    private readonly JwtSettings _settings = new()
    {
        Issuer = "TestIssuer",
        Audience = "TestAudience",
        SigningKey = "ThisIsATestSigningKeyWithAtLeast32Chars!",
        AccessTokenExpirationMinutes = 60,
        RefreshTokenExpirationDays = 7,
        ValidateLifetime = true
    };

    [Fact]
    public void GenerateAccessToken_Admin_ContainsAllNineRights()
    {
        var user = User.Create("admin@example.com", "hash", "Админ", "Тестов", null, UserRole.Admin);
        var store = new Mock<IManagerRightsStore>(MockBehavior.Strict);
        var service = new JwtTokenService(Options.Create(_settings), store.Object);

        var claims = ParseClaims(service.GenerateAccessToken(user).AccessToken);

        RightsOf(claims).Should().Equal(ManagerRights.All);
        store.Verify(s => s.ReadEnabledCodes(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public void GenerateAccessToken_Client_HasEmptyRights()
    {
        var user = User.Create("client@example.com", "hash", "Клиент", "Тестов", null, UserRole.Client);
        var store = new Mock<IManagerRightsStore>(MockBehavior.Strict);
        var service = new JwtTokenService(Options.Create(_settings), store.Object);

        var claims = ParseClaims(service.GenerateAccessToken(user).AccessToken);

        RightsOf(claims).Should().BeEmpty();
        store.Verify(s => s.ReadEnabledCodes(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public void GenerateAccessToken_Manager_ContainsStoredCodes()
    {
        var user = User.Create("manager@example.com", "hash", "Менеджер", "Тестов", null, UserRole.Manager);
        var store = new Mock<IManagerRightsStore>();
        store.Setup(s => s.ReadEnabledCodes(user.Id)).Returns(ManagerRights.ExistingManagers);
        var service = new JwtTokenService(Options.Create(_settings), store.Object);

        var claims = ParseClaims(service.GenerateAccessToken(user).AccessToken);

        RightsOf(claims).Should().Equal(ManagerRights.ExistingManagers);
    }

    private static IReadOnlyList<string> RightsOf(IEnumerable<Claim> claims) =>
        ManagerRights.Normalize(claims.Where(c => c.Type == ManagerRights.ClaimType).Select(c => c.Value));

    private static IEnumerable<Claim> ParseClaims(string token) =>
        new JwtSecurityTokenHandler().ReadJwtToken(token).Claims;
}
