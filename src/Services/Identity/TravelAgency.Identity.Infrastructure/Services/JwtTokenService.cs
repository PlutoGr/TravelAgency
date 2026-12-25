using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Application.Interfaces;
using TravelAgency.Identity.Application.Settings;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.Infrastructure.Services;

public sealed class JwtTokenService(IOptions<JwtSettings> settings, IManagerRightsStore rightsStore) : IJwtTokenService
{
    private readonly JwtSettings _settings = settings.Value;

    public AuthTokensDto GenerateAccessToken(User user)
    {
        var stored = user.Role == UserRole.Manager
            ? rightsStore.ReadEnabledCodes(user.Id)
            : [];
        var rights = ManagerRights.SnapshotForRole(user.Role.ToRoleString(), stored);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(ClaimTypes.Role, user.Role.ToRoleString()),
            new(SessionRevocationNames.ClaimType, user.SessionVersion.ToString(CultureInfo.InvariantCulture)),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        foreach (var code in rights)
            claims.Add(new Claim(ManagerRights.ClaimType, code));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_settings.SigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _settings.Issuer,
            audience: _settings.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_settings.AccessTokenExpirationMinutes),
            signingCredentials: credentials);

        var accessToken = new JwtSecurityTokenHandler().WriteToken(token);

        // Срок refresh-токена здесь неизвестен: его ставит обработчик login, register и refresh.
        return new AuthTokensDto(accessToken, string.Empty, token.ValidTo, default);
    }

    public string GenerateRefreshToken()
    {
        var randomBytes = RandomNumberGenerator.GetBytes(64);
        return Convert.ToBase64String(randomBytes);
    }
}
