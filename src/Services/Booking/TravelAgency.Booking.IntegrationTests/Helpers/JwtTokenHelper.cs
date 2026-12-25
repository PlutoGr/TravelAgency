using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Booking.IntegrationTests.Helpers;

public static class JwtTokenHelper
{
    private const string Issuer = "TestIssuer";
    private const string Audience = "TestAudience";
    private const string SigningKey = "TestSigningKeyWithAtLeast32CharactersForHMAC";

    public static string GenerateToken(Guid userId, string role) =>
        GenerateToken(userId, role, DefaultRights(role));

    public static string GenerateToken(Guid userId, string role, IReadOnlyList<string> rights)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Role, role),
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
        };
        foreach (var code in rights)
            claims.Add(new Claim(ManagerRights.ClaimType, code));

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
