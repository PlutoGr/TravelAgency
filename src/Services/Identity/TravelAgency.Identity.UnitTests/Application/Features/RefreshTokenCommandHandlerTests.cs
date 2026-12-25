using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Application.Features.Auth.Commands.RefreshToken;
using TravelAgency.Identity.Application.Interfaces;
using TravelAgency.Identity.Application.Settings;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Interfaces;

namespace TravelAgency.Identity.UnitTests.Application.Features;

public class RefreshTokenCommandHandlerTests
{
    private readonly Mock<IUserRepository> _userRepoMock = new();
    private readonly Mock<IRefreshTokenRepository> _refreshTokenRepoMock = new();
    private readonly Mock<IJwtTokenService> _jwtServiceMock = new();
    private readonly Mock<IUserSessionLock> _sessionLockMock = new();
    private readonly CollectingLogger _logger = new();
    private readonly RefreshTokenCommandHandler _handler;

    private readonly JwtSettings _jwtSettings = new() { RefreshTokenExpirationDays = 7 };

    public RefreshTokenCommandHandlerTests()
    {
        _sessionLockMock
            .Setup(l => l.ExecuteAsync(It.IsAny<Guid>(), It.IsAny<Func<CancellationToken, Task<AuthTokensDto>>>(), It.IsAny<CancellationToken>()))
            .Returns((Guid _, Func<CancellationToken, Task<AuthTokensDto>> action, CancellationToken ct) => action(ct));
        _handler = new RefreshTokenCommandHandler(
            _userRepoMock.Object,
            _refreshTokenRepoMock.Object,
            _jwtServiceMock.Object,
            _sessionLockMock.Object,
            Options.Create(_jwtSettings),
            _logger);
    }

    [Fact]
    public async Task Handle_WithActiveToken_ReturnsNewAuthTokensDto()
    {
        var userId = Guid.NewGuid();
        var user = User.Create("u@example.com", "hash", "J", "D", null);
        var oldToken = RefreshToken.Create(userId, "old-refresh", DateTime.UtcNow.AddDays(7));
        var newRefreshStr = "new-refresh-token";
        var newAccessToken = "new.access.token";
        var expiresAt = DateTime.UtcNow.AddHours(1);

        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("old-refresh", It.IsAny<CancellationToken>()))
            .ReturnsAsync(oldToken);
        _userRepoMock.Setup(r => r.GetByIdAsync(oldToken.UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        RefreshToken? staged = null;
        _jwtServiceMock.Setup(j => j.GenerateAccessToken(user))
            .Returns(new AuthTokensDto(newAccessToken, string.Empty, expiresAt, DateTime.UtcNow.AddDays(1)));
        _jwtServiceMock.Setup(j => j.GenerateRefreshToken()).Returns(newRefreshStr);
        _refreshTokenRepoMock
            .Setup(r => r.TryRotateAsync(oldToken.Id, It.IsAny<RefreshToken>(), newRefreshStr, It.IsAny<CancellationToken>()))
            .Callback<Guid, RefreshToken, string, CancellationToken>((_, token, _, _) => staged = token)
            .ReturnsAsync(true);

        var command = new RefreshTokenCommand(new RefreshTokenRequest("old-refresh"));
        var result = await _handler.Handle(command, CancellationToken.None);

        result.AccessToken.Should().Be(newAccessToken);
        result.RefreshToken.Should().Be(newRefreshStr);
        result.ExpiresAt.Should().Be(expiresAt);
        result.RefreshExpiresAt.Should().Be(staged!.ExpiresAt);
        result.RefreshExpiresAt.Should().NotBe(result.ExpiresAt);
        result.RefreshExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddDays(7), TimeSpan.FromSeconds(5));
        staged.Token.Should().Be(RefreshToken.Hash(newRefreshStr));
        staged.Token.Should().NotBe(newRefreshStr);
    }

    [Fact]
    public async Task Handle_WithActiveToken_RotatesWithoutKeepingPlaintext()
    {
        var userId = Guid.NewGuid();
        var user = User.Create("u@example.com", "hash", "J", "D", null);
        var oldToken = RefreshToken.Create(userId, "old-refresh", DateTime.UtcNow.AddDays(7));

        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("old-refresh", It.IsAny<CancellationToken>()))
            .ReturnsAsync(oldToken);
        _userRepoMock.Setup(r => r.GetByIdAsync(oldToken.UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _jwtServiceMock.Setup(j => j.GenerateAccessToken(It.IsAny<User>()))
            .Returns(new AuthTokensDto("t", string.Empty, DateTime.UtcNow.AddHours(1), default));
        _jwtServiceMock.Setup(j => j.GenerateRefreshToken()).Returns("new-rt");
        _refreshTokenRepoMock
            .Setup(r => r.TryRotateAsync(oldToken.Id, It.IsAny<RefreshToken>(), "new-rt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        await _handler.Handle(new RefreshTokenCommand(new RefreshTokenRequest("old-refresh")), CancellationToken.None);

        _refreshTokenRepoMock.Verify(
            r => r.TryRotateAsync(oldToken.Id, It.Is<RefreshToken>(token => token.Token == RefreshToken.Hash("new-rt")), "new-rt", It.IsAny<CancellationToken>()),
            Times.Once);
        _logger.Messages.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenTokenNotFound_ThrowsUnauthorizedException()
    {
        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((RefreshToken?)null);

        var act = async () => await _handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("nonexistent")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
    }

    [Fact]
    public async Task Handle_WhenTokenInactive_ThrowsUnauthorizedException()
    {
        var expiredToken = RefreshToken.Create(Guid.NewGuid(), "expired-t", DateTime.UtcNow.AddSeconds(-1));

        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("expired-t", It.IsAny<CancellationToken>()))
            .ReturnsAsync(expiredToken);

        var act = async () => await _handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("expired-t")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(
            r => r.RevokeAllByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_WhenTokenRevoked_RevokesActiveSessionsAndThrowsUnauthorizedException()
    {
        var revokedToken = RefreshToken.Create(Guid.NewGuid(), "revoked-t", DateTime.UtcNow.AddDays(7));
        revokedToken.Revoke();

        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("revoked-t", It.IsAny<CancellationToken>()))
            .ReturnsAsync(revokedToken);
        _refreshTokenRepoMock
            .Setup(r => r.RevokeAllByUserIdAsync(revokedToken.UserId, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var act = async () => await _handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("revoked-t")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(
            r => r.RevokeAllByUserIdAsync(revokedToken.UserId, It.IsAny<CancellationToken>()),
            Times.Once);
        _refreshTokenRepoMock.Verify(
            r => r.TryRotateAsync(It.IsAny<Guid>(), It.IsAny<RefreshToken>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _logger.Messages.Should().ContainSingle();
        _logger.Messages[0].Should().NotContain("revoked-t");
        _logger.Messages[0].Should().Contain(revokedToken.Id.ToString());
    }

    [Fact]
    public async Task Handle_WhenRotateLosesRace_ThrowsUnauthorizedWithoutRevokingFamily()
    {
        var userId = Guid.NewGuid();
        var user = User.Create("u@example.com", "hash", "J", "D", null);
        var oldToken = RefreshToken.Create(userId, "old-refresh", DateTime.UtcNow.AddDays(7));

        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("old-refresh", It.IsAny<CancellationToken>()))
            .ReturnsAsync(oldToken);
        _userRepoMock.Setup(r => r.GetByIdAsync(oldToken.UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _jwtServiceMock.Setup(j => j.GenerateAccessToken(It.IsAny<User>()))
            .Returns(new AuthTokensDto("t", string.Empty, DateTime.UtcNow.AddHours(1), default));
        _jwtServiceMock.Setup(j => j.GenerateRefreshToken()).Returns("new-rt");
        _refreshTokenRepoMock
            .Setup(r => r.TryRotateAsync(oldToken.Id, It.IsAny<RefreshToken>(), "new-rt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var act = async () => await _handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("old-refresh")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(
            r => r.RevokeAllByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _logger.Messages.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenUserIsBlocked_RevokesRefreshAndThrowsUnauthorized()
    {
        var user = User.Create("u@example.com", "hash", "J", "D", null);
        user.Block("спам", Guid.NewGuid(), DateTime.UtcNow);
        var oldToken = RefreshToken.Create(user.Id, "blocked-refresh", DateTime.UtcNow.AddDays(7));

        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("blocked-refresh", It.IsAny<CancellationToken>()))
            .ReturnsAsync(oldToken);
        _userRepoMock.Setup(r => r.GetByIdAsync(oldToken.UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _refreshTokenRepoMock
            .Setup(r => r.RevokeAllByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var act = async () => await _handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("blocked-refresh")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(r => r.RevokeAllByUserIdAsync(user.Id, It.IsAny<CancellationToken>()), Times.Once);
        _jwtServiceMock.Verify(j => j.GenerateAccessToken(It.IsAny<User>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WhenReturnToQueueIsPending_RevokesRefreshAndThrowsUnauthorized()
    {
        var user = User.Create("u@example.com", "hash", "J", "D", null);
        user.EnsurePendingReturnOperation();
        var oldToken = RefreshToken.Create(user.Id, "pending-refresh", DateTime.UtcNow.AddDays(7));

        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("pending-refresh", It.IsAny<CancellationToken>()))
            .ReturnsAsync(oldToken);
        _userRepoMock.Setup(r => r.GetByIdAsync(oldToken.UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _refreshTokenRepoMock
            .Setup(r => r.RevokeAllByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var act = async () => await _handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("pending-refresh")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(r => r.RevokeAllByUserIdAsync(user.Id, It.IsAny<CancellationToken>()), Times.Once);
        _jwtServiceMock.Verify(j => j.GenerateAccessToken(It.IsAny<User>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WhenSessionClosesAfterRotate_RevokesOnlyReplacement()
    {
        var user = User.Create("u@example.com", "hash", "J", "D", null);
        var oldToken = RefreshToken.Create(user.Id, "old-refresh", DateTime.UtcNow.AddDays(7));
        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("old-refresh", It.IsAny<CancellationToken>()))
            .ReturnsAsync(oldToken);
        _userRepoMock.Setup(r => r.GetByIdAsync(oldToken.UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _jwtServiceMock.Setup(j => j.GenerateAccessToken(user))
            .Returns(new AuthTokensDto("t", string.Empty, DateTime.UtcNow.AddHours(1), default));
        _jwtServiceMock.Setup(j => j.GenerateRefreshToken()).Returns("new-rt");
        _refreshTokenRepoMock
            .Setup(r => r.TryRotateAsync(oldToken.Id, It.IsAny<RefreshToken>(), "new-rt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var reloads = 0;
        _userRepoMock.Setup(r => r.ReloadAsync(user, It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                reloads++;
                if (reloads >= 2)
                    user.EnsurePendingReturnOperation();
            })
            .Returns(Task.CompletedTask);
        _refreshTokenRepoMock.Setup(r => r.RevokeAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var act = async () => await _handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("old-refresh")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(r => r.RevokeAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Once);
        _refreshTokenRepoMock.Verify(
            r => r.RevokeAllByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_WhenReplacementRevokedWithoutNextRotation_DoesNotRevokeLaterSessions()
    {
        var user = User.Create("u@example.com", "hash", "J", "D", null);
        var oldToken = RefreshToken.Create(user.Id, "old-refresh", DateTime.UtcNow.AddDays(7));
        oldToken.Revoke("new-rt");
        var replacement = RefreshToken.Create(user.Id, "new-rt", DateTime.UtcNow.AddDays(7));
        replacement.Revoke();

        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("old-refresh", It.IsAny<CancellationToken>()))
            .ReturnsAsync(oldToken);
        _userRepoMock.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _refreshTokenRepoMock.Setup(r => r.GetByHashAsync(oldToken.ReplacedByToken!, It.IsAny<CancellationToken>()))
            .ReturnsAsync(replacement);

        var act = async () => await _handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("old-refresh")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(
            r => r.RevokeAllByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_WhenRevokedTokenRetriedAfterLaterLogin_DoesNotRevokeLaterSessions()
    {
        var user = User.Create("u@example.com", "hash", "J", "D", null);
        var revoked = RefreshToken.Create(user.Id, "old-refresh", DateTime.UtcNow.AddDays(7));
        revoked.Revoke();
        var later = RefreshToken.Create(user.Id, "later-refresh", DateTime.UtcNow.AddDays(7));

        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("old-refresh", It.IsAny<CancellationToken>()))
            .ReturnsAsync(revoked);
        _userRepoMock.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _refreshTokenRepoMock.Setup(r => r.GetActiveByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([later]);

        var act = async () => await _handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("old-refresh")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(
            r => r.RevokeAllByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_WhenRevokedTokenRetriedDuringPendingReturn_DoesNotRevokeLaterSessions()
    {
        var user = User.Create("u@example.com", "hash", "J", "D", null);
        user.EnsurePendingReturnOperation();
        var oldToken = RefreshToken.Create(user.Id, "old-refresh", DateTime.UtcNow.AddDays(7));
        oldToken.Revoke("new-rt");

        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("old-refresh", It.IsAny<CancellationToken>()))
            .ReturnsAsync(oldToken);
        _userRepoMock.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        var act = async () => await _handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("old-refresh")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(
            r => r.RevokeAllByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_WhenOlderRotatedTokenIsReusedAfterNextRotation_RevokesActiveSessions()
    {
        var user = User.Create("u@example.com", "hash", "J", "D", null);
        var first = RefreshToken.Create(user.Id, "t1", DateTime.UtcNow.AddDays(7));
        first.Revoke("t2");
        var second = RefreshToken.Create(user.Id, "t2", DateTime.UtcNow.AddDays(7));
        second.Revoke("t3");

        _refreshTokenRepoMock.Setup(r => r.GetByTokenAsync("t1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(first);
        _userRepoMock.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _refreshTokenRepoMock.Setup(r => r.RevokeAllByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var act = async () => await _handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("t1")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(r => r.RevokeAllByUserIdAsync(user.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    private sealed class CollectingLogger : ILogger<RefreshTokenCommandHandler>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }
}
