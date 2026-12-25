using TravelAgency.Identity.Domain.Entities;

namespace TravelAgency.Identity.Domain.Interfaces;

public interface IRefreshTokenRepository
{
    Task<RefreshToken?> GetByTokenAsync(string token, CancellationToken ct = default);
    Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken ct = default);
    Task RevokeAsync(RefreshToken refreshToken, CancellationToken ct = default);
    Task<IReadOnlyList<RefreshToken>> GetActiveByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(RefreshToken refreshToken, CancellationToken ct = default);
    void Stage(RefreshToken refreshToken);
    Task UpdateAsync(RefreshToken refreshToken, CancellationToken ct = default);
    Task RevokeAllByUserIdAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Отзывает активный токен и записывает замену одной транзакцией.
    /// false, если строка уже отозвана (параллельный обмен).
    /// </summary>
    Task<bool> TryRotateAsync(
        Guid activeTokenId,
        RefreshToken replacement,
        string replacementPlaintext,
        CancellationToken ct = default);
}
