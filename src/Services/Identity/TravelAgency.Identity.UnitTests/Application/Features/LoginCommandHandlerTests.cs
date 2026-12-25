using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Application.Features.Auth;
using TravelAgency.Identity.Application.Features.Auth.Commands.Login;
using TravelAgency.Identity.Application.Interfaces;
using TravelAgency.Identity.Application.Settings;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;

namespace TravelAgency.Identity.UnitTests.Application.Features;

public class LoginCommandHandlerTests
{
    private readonly Mock<IUserRepository> _userRepoMock = new();
    private readonly Mock<IRefreshTokenRepository> _refreshTokenRepoMock = new();
    private readonly Mock<IJwtTokenService> _jwtServiceMock = new();
    private readonly Mock<IPasswordHasher> _passwordHasherMock = new();
    private readonly Mock<ILockoutService> _lockoutMock = new();
    private readonly Mock<ISiteSettingsRepository> _settingsMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<IUserSessionLock> _sessionLockMock = new();
    private readonly LoginCommandHandler _handler;

    private readonly JwtSettings _jwtSettings = new()
    {
        Issuer = "issuer",
        Audience = "audience",
        SigningKey = "key",
        AccessTokenExpirationMinutes = 15,
        RefreshTokenExpirationDays = 7
    };

    public LoginCommandHandlerTests()
    {
        _lockoutMock.Setup(l => l.IsLockedOut(It.IsAny<string>())).Returns(false);
        _sessionLockMock
            .Setup(l => l.ExecuteAsync(It.IsAny<Guid>(), It.IsAny<Func<CancellationToken, Task<AuthTokensDto>>>(), It.IsAny<CancellationToken>()))
            .Returns((Guid _, Func<CancellationToken, Task<AuthTokensDto>> action, CancellationToken ct) => action(ct));
        _handler = new LoginCommandHandler(
            _userRepoMock.Object,
            _refreshTokenRepoMock.Object,
            _jwtServiceMock.Object,
            _passwordHasherMock.Object,
            _lockoutMock.Object,
            _settingsMock.Object,
            _unitOfWorkMock.Object,
            _sessionLockMock.Object,
            Options.Create(_jwtSettings));
    }

    [Fact]
    public async Task Handle_WithValidCredentials_ReturnsAuthTokensDto()
    {
        var user = User.Create("user@example.com", "hashedPw", "John", "Doe", null);
        var expectedAccessToken = "access.token.here";
        var expiresAt = DateTime.UtcNow.AddHours(1);
        var expectedRefreshToken = "refresh-token-base64";

        _userRepoMock.Setup(r => r.GetByEmailAsync("user@example.com", It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _passwordHasherMock.Setup(h => h.Verify("myPassword", "hashedPw")).Returns(true);
        RefreshToken? staged = null;
        _jwtServiceMock.Setup(j => j.GenerateAccessToken(user))
            .Returns(new AuthTokensDto(expectedAccessToken, string.Empty, expiresAt, DateTime.UtcNow.AddDays(1)));
        _jwtServiceMock.Setup(j => j.GenerateRefreshToken()).Returns(expectedRefreshToken);
        _refreshTokenRepoMock.Setup(r => r.Stage(It.IsAny<RefreshToken>()))
            .Callback<RefreshToken>(token => staged = token);

        var command = new LoginCommand(new LoginRequest("user@example.com", "myPassword"));
        var result = await _handler.Handle(command, CancellationToken.None);

        result.AccessToken.Should().Be(expectedAccessToken);
        result.RefreshToken.Should().Be(expectedRefreshToken);
        result.ExpiresAt.Should().Be(expiresAt);
        result.RefreshExpiresAt.Should().Be(staged!.ExpiresAt);
        result.RefreshExpiresAt.Should().NotBe(result.ExpiresAt);
        result.RefreshExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddDays(7), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Handle_WhenUserNotFound_ThrowsUnauthorizedException()
    {
        _userRepoMock.Setup(r => r.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        var command = new LoginCommand(new LoginRequest("notfound@example.com", "pass"));

        var act = async () => await _handler.Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _lockoutMock.Verify(l => l.RecordFailedAttempt("notfound@example.com"), Times.Once);
    }

    [Fact]
    public async Task Handle_WhenPasswordInvalid_ThrowsUnauthorizedException()
    {
        var user = User.Create("user@example.com", "hashedPw", "John", "Doe", null);
        _userRepoMock.Setup(r => r.GetByEmailAsync("user@example.com", It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _passwordHasherMock.Setup(h => h.Verify("wrongPassword", "hashedPw")).Returns(false);

        var command = new LoginCommand(new LoginRequest("user@example.com", "wrongPassword"));

        var act = async () => await _handler.Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _lockoutMock.Verify(l => l.RecordFailedAttempt("user@example.com"), Times.Once);
    }

    [Fact]
    public async Task Handle_WithValidCredentials_StagesRefreshToken()
    {
        var user = User.Create("user@example.com", "hashedPw", "John", "Doe", null);
        _userRepoMock.Setup(r => r.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _passwordHasherMock.Setup(h => h.Verify(It.IsAny<string>(), It.IsAny<string>())).Returns(true);
        _jwtServiceMock.Setup(j => j.GenerateAccessToken(It.IsAny<User>()))
            .Returns(new AuthTokensDto("token", string.Empty, DateTime.UtcNow.AddHours(1), default));
        _jwtServiceMock.Setup(j => j.GenerateRefreshToken()).Returns("refreshToken");

        var command = new LoginCommand(new LoginRequest("user@example.com", "pass"));
        await _handler.Handle(command, CancellationToken.None);

        _refreshTokenRepoMock.Verify(r => r.Stage(It.IsAny<RefreshToken>()), Times.Once);
        _lockoutMock.Verify(l => l.ResetFailedAttempts("user@example.com"), Times.Once);
    }

    [Fact]
    public async Task Handle_WhenLockedOut_ThrowsUnauthorizedException()
    {
        _lockoutMock.Setup(l => l.IsLockedOut("locked@example.com")).Returns(true);

        var command = new LoginCommand(new LoginRequest("locked@example.com", "password"));

        var act = async () => await _handler.Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _userRepoMock.Verify(r => r.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _lockoutMock.Verify(l => l.RecordFailedAttempt(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WhenPasswordMatchesAndUserIsBlocked_ThrowsAccountBlockedWithSupportPhone()
    {
        var user = User.Create("user@example.com", "hashedPw", "John", "Doe", null);
        user.Block("спам", Guid.NewGuid(), DateTime.UtcNow);
        _userRepoMock.Setup(r => r.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _passwordHasherMock.Setup(h => h.Verify("myPassword", "hashedPw")).Returns(true);
        _settingsMock.Setup(s => s.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SiteSettings { SupportPhone = "+79990001122" });

        var act = async () => await _handler.Handle(
            new LoginCommand(new LoginRequest("user@example.com", "myPassword")),
            CancellationToken.None);

        var error = await act.Should().ThrowAsync<AccountBlockedException>();
        error.Which.Message.Should().Be(AccountAccessText.Blocked("+79990001122"));
        _refreshTokenRepoMock.Verify(r => r.Stage(It.IsAny<RefreshToken>()), Times.Never);
        user.LastLoginAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenReturnToQueueIsPending_ThrowsUnauthorized()
    {
        var user = User.Create("manager@example.com", "hashedPw", "Мария", "Иванова", null, UserRole.Manager);
        user.EnsurePendingReturnOperation();
        _userRepoMock.Setup(r => r.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _passwordHasherMock.Setup(h => h.Verify("myPassword", "hashedPw")).Returns(true);

        var act = async () => await _handler.Handle(
            new LoginCommand(new LoginRequest("manager@example.com", "myPassword")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(r => r.Stage(It.IsAny<RefreshToken>()), Times.Never);
        user.LastLoginAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenReloadShowsPendingReturn_DoesNotKeepRefreshToken()
    {
        var user = User.Create("manager@example.com", "hashedPw", "Мария", "Иванова", null, UserRole.Manager);
        _userRepoMock.Setup(r => r.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _passwordHasherMock.Setup(h => h.Verify("myPassword", "hashedPw")).Returns(true);
        var reloads = 0;
        _userRepoMock.Setup(r => r.ReloadAsync(user, It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                reloads++;
                if (reloads >= 2)
                    user.EnsurePendingReturnOperation();
            })
            .Returns(Task.CompletedTask);
        _jwtServiceMock.Setup(j => j.GenerateAccessToken(user))
            .Returns(new AuthTokensDto("access", "refresh", DateTime.UtcNow.AddMinutes(15), DateTime.UtcNow.AddDays(7)));
        _jwtServiceMock.Setup(j => j.GenerateRefreshToken()).Returns("refresh");
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        _refreshTokenRepoMock.Setup(r => r.RevokeAllByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var act = async () => await _handler.Handle(
            new LoginCommand(new LoginRequest("manager@example.com", "myPassword")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(r => r.RevokeAllByUserIdAsync(user.Id, It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public async Task Handle_WhenPasswordChangesBeforeLock_ThrowsUnauthorized()
    {
        var user = User.Create("user@example.com", "hashedPw", "John", "Doe", null);
        _userRepoMock.Setup(r => r.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _passwordHasherMock.Setup(h => h.Verify("myPassword", "hashedPw")).Returns(true);
        _userRepoMock.Setup(r => r.ReloadAsync(user, It.IsAny<CancellationToken>()))
            .Callback(() => user.ChangePassword("new-hash"))
            .Returns(Task.CompletedTask);

        var act = async () => await _handler.Handle(
            new LoginCommand(new LoginRequest("user@example.com", "myPassword")),
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedException>();
        _refreshTokenRepoMock.Verify(r => r.Stage(It.IsAny<RefreshToken>()), Times.Never);
    }
}
