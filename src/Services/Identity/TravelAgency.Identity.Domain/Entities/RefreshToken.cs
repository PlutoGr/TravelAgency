using System.Security.Cryptography;
using System.Text;
using TravelAgency.Identity.Domain.Exceptions;

namespace TravelAgency.Identity.Domain.Entities;

public class RefreshToken
{
    public const int HashLength = 64;

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public User User { get; private set; } = null!;
    /// <summary>SHA-256 (hex) от значения токена. Само значение не хранится.</summary>
    public string Token { get; private set; } = null!;
    public DateTime ExpiresAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }
    /// <summary>SHA-256 (hex) токена, который заменил этот, либо null.</summary>
    public string? ReplacedByToken { get; private set; }

    public bool IsExpired => IsExpiredAt(TimeProvider.System);
    public bool IsRevoked => RevokedAt != null;
    public bool IsActive => IsActiveAt(TimeProvider.System);

    public bool IsExpiredAt(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return clock.GetUtcNow().UtcDateTime >= ExpiresAt;
    }

    public bool IsActiveAt(TimeProvider clock) => !IsRevoked && !IsExpiredAt(clock);

    private RefreshToken() { }

    public static string Hash(string token)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    public static RefreshToken Create(Guid userId, string token, DateTime expiresAt, TimeProvider? clock = null)
    {
        return new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Token = Hash(token),
            ExpiresAt = expiresAt,
            CreatedAt = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime
        };
    }

    public void Revoke(string? replacedByToken = null, TimeProvider? clock = null)
    {
        if (IsRevoked)
            throw new IdentityDomainException("Refresh token has already been revoked.");

        RevokedAt = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        ReplacedByToken = replacedByToken is null ? null : Hash(replacedByToken);
    }
}
