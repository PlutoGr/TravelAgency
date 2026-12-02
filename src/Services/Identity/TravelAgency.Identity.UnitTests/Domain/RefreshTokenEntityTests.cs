using FluentAssertions;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Exceptions;

namespace TravelAgency.Identity.UnitTests.Domain;

public class RefreshTokenEntityTests
{
    [Fact]
    public void Create_WithValidParameters_SetsAllPropertiesCorrectly()
    {
        var userId = Guid.NewGuid();
        var clock = new FixedClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var expires = new DateTime(2026, 10, 8, 12, 0, 0, DateTimeKind.Utc);

        var token = RefreshToken.Create(userId, "abc123token", expires, clock);

        token.Id.Should().NotBe(Guid.Empty);
        token.UserId.Should().Be(userId);
        token.Token.Should().Be(RefreshToken.Hash("abc123token"));
        token.Token.Should().NotBe("abc123token");
        token.Token.Should().MatchRegex("^[0-9a-f]{64}$");
        token.ExpiresAt.Should().Be(expires);
        token.CreatedAt.Should().Be(clock.GetUtcNow().UtcDateTime);
        token.RevokedAt.Should().BeNull();
        token.ReplacedByToken.Should().BeNull();
    }

    [Fact]
    public void Create_EachCall_GeneratesUniqueId()
    {
        var userId = Guid.NewGuid();
        var expires = new DateTime(2026, 10, 8, 12, 0, 0, DateTimeKind.Utc);

        var t1 = RefreshToken.Create(userId, "token1", expires);
        var t2 = RefreshToken.Create(userId, "token2", expires);

        t1.Id.Should().NotBe(t2.Id);
    }

    [Fact]
    public void IsExpired_WhenExpiresAtIsInFuture_ReturnsFalse()
    {
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        token.IsExpired.Should().BeFalse();
    }

    [Fact]
    public void IsExpired_WhenExpiresAtIsInPast_ReturnsTrue()
    {
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        token.IsExpired.Should().BeTrue();
    }

    [Fact]
    public void IsRevoked_WhenNotRevoked_ReturnsFalse()
    {
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        token.IsRevoked.Should().BeFalse();
    }

    [Fact]
    public void IsRevoked_AfterRevoke_ReturnsTrue()
    {
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        token.Revoke();

        token.IsRevoked.Should().BeTrue();
    }

    [Fact]
    public void IsActive_WhenNotExpiredAndNotRevoked_ReturnsTrue()
    {
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        token.IsActive.Should().BeTrue();
    }

    [Fact]
    public void IsActive_WhenExpired_ReturnsFalse()
    {
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        token.IsActive.Should().BeFalse();
    }

    [Fact]
    public void IsActive_WhenRevoked_ReturnsFalse()
    {
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        token.Revoke();

        token.IsActive.Should().BeFalse();
    }

    [Fact]
    public void IsExpiredAt_And_IsActiveAt_FollowTheSuppliedClock()
    {
        var expires = new DateTime(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);
        var token = RefreshToken.Create(Guid.NewGuid(), "t", expires);
        var before = new FixedClock(new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero));
        var exact = new FixedClock(new DateTimeOffset(expires, TimeSpan.Zero));
        var after = new FixedClock(new DateTimeOffset(2026, 11, 3, 12, 0, 1, TimeSpan.Zero));

        token.IsExpiredAt(before).Should().BeFalse();
        token.IsActiveAt(before).Should().BeTrue();
        token.IsExpiredAt(exact).Should().BeTrue();
        token.IsActiveAt(exact).Should().BeFalse();
        token.IsExpiredAt(after).Should().BeTrue();
        token.IsActiveAt(after).Should().BeFalse();

        token.Revoke();
        token.IsActiveAt(before).Should().BeFalse();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void Revoke_SetsRevokedAtToUtcNow()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc), clock);

        token.Revoke(clock: clock);

        token.RevokedAt.Should().Be(clock.GetUtcNow().UtcDateTime);
    }

    [Fact]
    public void Revoke_WithReplacedByToken_SetsReplacedByToken()
    {
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        token.Revoke("newToken123");

        token.ReplacedByToken.Should().Be(RefreshToken.Hash("newToken123"));
        token.ReplacedByToken.Should().NotBe("newToken123");
    }

    [Fact]
    public void Revoke_WithoutReplacedByToken_LeavesReplacedByTokenNull()
    {
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        token.Revoke();

        token.ReplacedByToken.Should().BeNull();
    }

    // ── FIX-006: Revoke guard clause ──────────────────────────────────────────

    [Fact]
    public void Revoke_WhenAlreadyRevoked_ThrowsIdentityDomainException()
    {
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        token.Revoke();

        var act = () => token.Revoke();

        act.Should().Throw<IdentityDomainException>()
            .WithMessage("*already been revoked*");
    }

    [Fact]
    public void Revoke_WhenNotRevoked_SetsRevokedAt()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var token = RefreshToken.Create(Guid.NewGuid(), "t", new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc), clock);

        token.Revoke(clock: clock);

        token.RevokedAt.Should().Be(clock.GetUtcNow().UtcDateTime);
        token.IsRevoked.Should().BeTrue();
    }
}
