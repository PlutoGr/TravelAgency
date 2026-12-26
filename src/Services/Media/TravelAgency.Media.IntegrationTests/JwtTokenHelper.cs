using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace TravelAgency.Media.IntegrationTests;

public static class JwtTokenHelper
{
    private const string Issuer = "test-issuer";
    private const string Audience = "test-audience";
    private const string SigningKey = "test-signing-key-must-be-at-least-32-chars-long!";

    public static string GenerateToken(string userId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", string role = "Client") =>
        GenerateToken(userId, role, DefaultRights(role));

    public static string GenerateToken(string userId, string role, IReadOnlyList<string> rights)
    {
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, userId),
            new Claim(ClaimTypes.Role, role),
            new Claim(JwtRegisteredClaimNames.Sub, userId),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        foreach (var code in rights)
            claims.Add(new Claim(TravelAgency.Shared.Contracts.Authorization.ManagerRights.ClaimType, code));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            expires: new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static IReadOnlyList<string> DefaultRights(string role)
    {
        if (string.Equals(role, "Admin", StringComparison.Ordinal))
            return TravelAgency.Shared.Contracts.Authorization.ManagerRights.All;
        if (string.Equals(role, "Manager", StringComparison.Ordinal))
            return TravelAgency.Shared.Contracts.Authorization.ManagerRights.ExistingManagers;
        return [];
    }
}
