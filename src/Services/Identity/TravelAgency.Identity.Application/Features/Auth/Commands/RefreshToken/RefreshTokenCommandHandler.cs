using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Application.Interfaces;
using TravelAgency.Identity.Application.Settings;
using TravelAgency.Identity.Domain.Interfaces;

namespace TravelAgency.Identity.Application.Features.Auth.Commands.RefreshToken;

public sealed class RefreshTokenCommandHandler(
    IUserRepository userRepository,
    IRefreshTokenRepository refreshTokenRepository,
    IJwtTokenService jwtTokenService,
    IUserSessionLock sessionLock,
    IOptions<JwtSettings> jwtSettings,
    ILogger<RefreshTokenCommandHandler> logger)
    : IRequestHandler<RefreshTokenCommand, AuthTokensDto>
{
    private readonly JwtSettings _jwtSettings = jwtSettings.Value;

    public async Task<AuthTokensDto> Handle(RefreshTokenCommand command, CancellationToken cancellationToken)
    {
        var oldToken = await refreshTokenRepository.GetByTokenAsync(command.Request.RefreshToken, cancellationToken)
            ?? throw new UnauthorizedException("Invalid or expired refresh token.");

        return await sessionLock.ExecuteAsync(
            oldToken.UserId,
            ct => RotateAsync(command.Request.RefreshToken, oldToken.UserId, ct),
            cancellationToken);
    }

    private async Task<AuthTokensDto> RotateAsync(
        string refreshToken,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var oldToken = await refreshTokenRepository.GetByTokenAsync(refreshToken, cancellationToken)
            ?? throw new UnauthorizedException("Invalid or expired refresh token.");

        if (oldToken.IsRevoked)
        {
            var owner = await userRepository.GetByIdAsync(userId, cancellationToken);
            if (owner is not null)
                await userRepository.ReloadAsync(owner, cancellationToken);

            // Повтор во время возврата заявок или блокировки не гасит более поздний вход.
            if (owner is not null && (owner.IsBlocked || owner.PendingReturnOperationId is not null))
                throw new UnauthorizedException("Invalid or expired refresh token.");

            // Замена отозвана без следующей ротации: клиент не получил продолжение цепочки.
            if (oldToken.ReplacedByToken is string replacementHash)
            {
                var replacement = await refreshTokenRepository.GetByHashAsync(replacementHash, cancellationToken);
                if (replacement is { IsRevoked: true, ReplacedByToken: null })
                    throw new UnauthorizedException("Invalid or expired refresh token.");
            }
            else if (oldToken.RevokedAt is DateTime revokedAt)
            {
                // Токен погашен без ротации: более поздний вход другой семьи не снимается.
                var active = await refreshTokenRepository.GetActiveByUserIdAsync(oldToken.UserId, cancellationToken) ?? [];
                if (active.Any(token => token.CreatedAt >= revokedAt))
                    throw new UnauthorizedException("Invalid or expired refresh token.");
            }

            // Уже отозванный токен: гасятся все активные сессии. Значение токена в лог не пишется.
            logger.LogWarning(
                "Повторное использование отозванного refresh-токена. UserId: {UserId}, RefreshTokenId: {RefreshTokenId}.",
                oldToken.UserId,
                oldToken.Id);
            await refreshTokenRepository.RevokeAllByUserIdAsync(oldToken.UserId, cancellationToken);
            throw new UnauthorizedException("Invalid or expired refresh token.");
        }

        if (!oldToken.IsActive)
            throw new UnauthorizedException("Invalid or expired refresh token.");

        var user = await userRepository.GetByIdAsync(oldToken.UserId, cancellationToken)
            ?? throw new UnauthorizedException("Invalid or expired refresh token.");
        await userRepository.ReloadAsync(user, cancellationToken);

        if (user.IsBlocked || user.PendingReturnOperationId is not null)
        {
            await refreshTokenRepository.RevokeAllByUserIdAsync(user.Id, cancellationToken);
            throw new UnauthorizedException("Invalid or expired refresh token.");
        }

        var sessionVersion = user.SessionVersion;
        var accessTokenDto = jwtTokenService.GenerateAccessToken(user);
        var newRefreshTokenString = jwtTokenService.GenerateRefreshToken();
        var newRefreshToken = Domain.Entities.RefreshToken.Create(
            user.Id,
            newRefreshTokenString,
            DateTime.UtcNow.AddDays(_jwtSettings.RefreshTokenExpirationDays));

        var rotated = await refreshTokenRepository.TryRotateAsync(
            oldToken.Id,
            newRefreshToken,
            newRefreshTokenString,
            cancellationToken);

        if (!rotated)
            throw new UnauthorizedException("Invalid or expired refresh token.");

        await userRepository.ReloadAsync(user, cancellationToken);
        if (user.IsBlocked
            || user.PendingReturnOperationId is not null
            || user.SessionVersion != sessionVersion)
        {
            await refreshTokenRepository.RevokeAsync(newRefreshToken, cancellationToken);
            throw new UnauthorizedException("Invalid or expired refresh token.");
        }

        return new AuthTokensDto(
            accessTokenDto.AccessToken,
            newRefreshTokenString,
            accessTokenDto.ExpiresAt,
            newRefreshToken.ExpiresAt);
    }
}
