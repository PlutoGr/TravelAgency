using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.IntegrationTests.Helpers;

/// <summary>
/// Generates JWT tokens for Chat API integration tests.
/// Uses same Issuer, Audience, and SigningKey as Chat appsettings.json (aligned with Identity).
/// </summary>
public static class JwtTokenHelper
{
    private const string Issuer = "TravelAgency.Identity";
    private const string Audience = "TravelAgency";
    private const string SigningKey = "TestSigningKeyWithAtLeast32CharactersForHMAC";

    /// <summary>
    /// Generates a valid JWT for the Chat API with Client role.
    /// </summary>
    public static string GenerateToken(Guid? userId = null, string role = AppRoles.Client, long? sessionVersion = null) =>
        GenerateToken(userId, role, DefaultRights(role), sessionVersion);

    public static string GenerateToken(Guid userId, string role, IReadOnlyList<string> rights) =>
        GenerateToken(userId, role, rights, sessionVersion: null);

    public static string GenerateToken(
        Guid? userId,
        string role,
        IReadOnlyList<string> rights,
        long? sessionVersion)
    {
        var id = userId ?? Guid.NewGuid();
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, id.ToString()),
            new(ClaimTypes.Role, role),
            new(JwtRegisteredClaimNames.Sub, id.ToString()),
        };
        foreach (var code in rights)
            claims.Add(new Claim(ManagerRights.ClaimType, code));
        if (sessionVersion is long version)
            claims.Add(new Claim(SessionRevocationNames.ClaimType, version.ToString(CultureInfo.InvariantCulture)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            expires: new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static IReadOnlyList<string> DefaultRights(string role)
    {
        if (role == AppRoles.Admin)
            return ManagerRights.All;
        if (role == AppRoles.Manager)
            return ManagerRights.ExistingManagers;
        return [];
    }
}
