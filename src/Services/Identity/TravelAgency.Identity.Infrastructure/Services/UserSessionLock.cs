using Microsoft.EntityFrameworkCore;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Application.Interfaces;
using TravelAgency.Identity.Infrastructure.Persistence;

namespace TravelAgency.Identity.Infrastructure.Services;

public sealed class UserSessionLock(IdentityDbContext dbContext) : IUserSessionLock
{
    public async Task ExecuteAsync(Guid userId, Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        await ExecuteAsync(userId, async ct =>
        {
            await action(ct);
            return true;
        }, cancellationToken);
    }

    public async Task<T> ExecuteAsync<T>(
        Guid userId,
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        var started = dbContext.Database.CurrentTransaction is null;
        if (started)
            await dbContext.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            await LockRowAsync(userId, cancellationToken);
            var result = await action(cancellationToken);
            if (started && dbContext.Database.CurrentTransaction is { } current)
                await current.CommitAsync(cancellationToken);
            return result;
        }
        catch (UnauthorizedException)
        {
            // Отзыв токенов при отказе в сессии должен сохраниться.
            if (started && dbContext.Database.CurrentTransaction is { } current)
                await current.CommitAsync(cancellationToken);
            throw;
        }
        catch
        {
            if (started && dbContext.Database.CurrentTransaction is { } current)
                await current.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task LockRowAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!dbContext.Database.IsNpgsql())
            return;

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE",
            cancellationToken);
    }
}
