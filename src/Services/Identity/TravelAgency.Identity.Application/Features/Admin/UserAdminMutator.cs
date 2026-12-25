using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Application.Interfaces;
using TravelAgency.Identity.Application.Settings;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.Application.Features.Admin;

public sealed class UserAdminMutator(
    ICurrentUserService currentUser,
    IUserRepository userRepository,
    IManagerRightsStore rightsStore,
    IUserAdminAuditRepository auditRepository,
    IRefreshTokenRepository refreshTokenRepository,
    IUserAdminLock adminLock,
    IUserSessionLock sessionLock,
    IUnitOfWork unitOfWork,
    ISessionRevocationStore sessionRevocationStore,
    IBookingQueueClient bookingQueue,
    IOptions<JwtSettings> jwtSettings,
    ILogger<UserAdminMutator> logger)
{
    private const int SessionPublishAttempts = 3;
    private const int MaxReturnPasses = 3;
    private static readonly TimeSpan SessionPublishRetryBaseDelay = TimeSpan.FromMilliseconds(50);

    private readonly JwtSettings _jwtSettings = jwtSettings.Value;

    public Task<AdminUserMutationResponse> ChangeRoleAsync(Guid targetId, string? role, CancellationToken cancellationToken)
    {
        EnsureSignedIn();
        if (string.IsNullOrWhiteSpace(role) || !TryParseRole(role, out var newRole))
            throw new BadRequestException(UserAdminText.UnknownRole);

        return ExecuteAsync(targetId, ct => ChangeRoleCore(targetId, newRole, ct), cancellationToken);
    }

    public Task<AdminUserMutationResponse> BlockAsync(Guid targetId, string? reason, CancellationToken cancellationToken)
    {
        EnsureSignedIn();
        var trimmed = reason?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            throw new BadRequestException(UserAdminText.ReasonRequired);
        if (trimmed.Length > User.MaxBlockReasonLength)
            throw new BadRequestException(UserAdminText.ReasonTooLong);

        return ExecuteAsync(targetId, ct => BlockCore(targetId, trimmed, ct), cancellationToken);
    }

    public Task<AdminUserMutationResponse> UnblockAsync(Guid targetId, CancellationToken cancellationToken)
    {
        EnsureSignedIn();
        return ExecuteAsync(targetId, ct => UnblockCore(targetId, ct), cancellationToken);
    }

    public Task<AdminUserMutationResponse> ChangeRightsAsync(
        Guid targetId,
        IReadOnlyList<string>? rights,
        CancellationToken cancellationToken)
    {
        EnsureSignedIn();
        return ExecuteAsync(targetId, ct => ChangeRightsCore(targetId, rights, ct), cancellationToken);
    }

    private async Task<AdminUserMutationResponse> ExecuteAsync(
        Guid targetId,
        Func<CancellationToken, Task<MutationOutcome>> action,
        CancellationToken cancellationToken)
    {
        var outcome = await adminLock.ExecuteAsync(action, cancellationToken);
        if (outcome.Publish)
            await PublishAsync(targetId, outcome.Version, outcome.Blocked, cancellationToken);

        return new AdminUserMutationResponse(outcome.User, outcome.Message);
    }

    private async Task<MutationOutcome> ChangeRoleCore(Guid targetId, UserRole newRole, CancellationToken cancellationToken)
    {
        var target = await RequireTargetAsync(targetId, cancellationToken);
        var actor = await EnsureActorCanManageStaffAsync(cancellationToken);
        EnsureStaffTarget(actor, target, newRole, blocking: false);

        if (target.Role == newRole)
            return MutationOutcome.Quiet(await MapAsync(target, cancellationToken), UserAdminText.RoleUnchanged);

        if (currentUser.UserId == target.Id && target.Role.IsDowngradeTo(newRole))
            throw new BadRequestException(UserAdminText.SelfDowngrade);

        if (RemovesActiveAdmin(target, newRole, blocking: false)
            && await userRepository.CountActiveAdminsAsync(cancellationToken) <= 1)
            throw new BadRequestException(UserAdminText.LastAdmin);

        var oldRole = target.Role;
        var downgrade = oldRole.IsDowngradeTo(newRole);
        int? returnedCount = null;
        if (oldRole == UserRole.Manager && newRole == UserRole.Client)
            returnedCount = await ReturnManagerBookingsAsync(target, cancellationToken);

        return await sessionLock.ExecuteAsync(target.Id, async ct =>
        {
            await userRepository.ReloadAsync(target, ct);
            if (target.Role != oldRole)
                throw new ConflictException(UserAdminText.RoleUnchanged);

            var now = DateTime.UtcNow;
            target.ChangeRole(newRole);
            ApplyRightsRow(target.Id, oldRole, newRole);
            if (downgrade)
                target.RevokeSessions();

            auditRepository.Stage(UserAdminAudit.RoleChanged(
                target.Id,
                currentUser.UserId,
                oldRole.ToRoleString(),
                newRole.ToRoleString(),
                now));

            if (returnedCount is int count)
            {
                auditRepository.Stage(UserAdminAudit.BookingsReturnedToQueue(
                    target.Id,
                    currentUser.UserId,
                    count,
                    now));
                target.ClearPendingReturnOperation();
            }
            else
            {
                // Повышение или иная смена роли не продолжает возврат: иначе вход остаётся закрытым.
                target.ClearPendingReturnOperation();
            }

            if (downgrade)
                await refreshTokenRepository.RevokeAllByUserIdAsync(target.Id, ct);

            await unitOfWork.SaveChangesAsync(ct);
            return new MutationOutcome(
                await MapAsync(target, ct),
                UserAdminText.RoleChanged,
                Publish: downgrade,
                target.SessionVersion,
                target.IsBlocked);
        }, cancellationToken);
    }

    private async Task<MutationOutcome> BlockCore(Guid targetId, string reason, CancellationToken cancellationToken)
    {
        var target = await RequireTargetAsync(targetId, cancellationToken);
        if (currentUser.UserId == target.Id)
            throw new BadRequestException(UserAdminText.SelfBlock);

        var actor = await EnsureActorCanManageStaffAsync(cancellationToken);
        EnsureStaffTarget(actor, target, newRole: null, blocking: true);

        if (target.IsBlocked)
            throw new ConflictException(UserAdminText.AlreadyBlocked);

        if (RemovesActiveAdmin(target, newRole: null, blocking: true)
            && await userRepository.CountActiveAdminsAsync(cancellationToken) <= 1)
            throw new BadRequestException(UserAdminText.LastAdmin);

        int? returnedCount = null;
        if (target.Role == UserRole.Manager)
            returnedCount = await ReturnManagerBookingsAsync(target, cancellationToken);

        return await sessionLock.ExecuteAsync(target.Id, async ct =>
        {
            await userRepository.ReloadAsync(target, ct);
            if (target.IsBlocked)
                throw new ConflictException(UserAdminText.AlreadyBlocked);

            var now = DateTime.UtcNow;
            target.Block(reason, currentUser.UserId, now);
            auditRepository.Stage(UserAdminAudit.Blocked(target.Id, currentUser.UserId, target.BlockReason!, now));
            if (returnedCount is int count)
            {
                auditRepository.Stage(UserAdminAudit.BookingsReturnedToQueue(
                    target.Id,
                    currentUser.UserId,
                    count,
                    now));
                target.ClearPendingReturnOperation();
            }
            else
            {
                target.ClearPendingReturnOperation();
            }

            await refreshTokenRepository.RevokeAllByUserIdAsync(target.Id, ct);
            await unitOfWork.SaveChangesAsync(ct);

            return new MutationOutcome(
                await MapAsync(target, ct),
                UserAdminText.UserBlocked,
                Publish: true,
                target.SessionVersion,
                Blocked: true);
        }, cancellationToken);
    }

    private async Task<MutationOutcome> UnblockCore(Guid targetId, CancellationToken cancellationToken)
    {
        var target = await RequireTargetAsync(targetId, cancellationToken);
        var actor = await EnsureActorCanManageStaffAsync(cancellationToken);
        EnsureStaffTarget(actor, target, newRole: null, blocking: true);

        if (!target.IsBlocked)
            throw new ConflictException(UserAdminText.NotBlocked);

        var now = DateTime.UtcNow;
        target.Unblock(now);
        auditRepository.Stage(UserAdminAudit.Unblocked(target.Id, currentUser.UserId, now));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new MutationOutcome(
            await MapAsync(target, cancellationToken),
            UserAdminText.UserUnblocked,
            Publish: true,
            target.SessionVersion,
            Blocked: false);
    }

    private async Task<MutationOutcome> ChangeRightsCore(
        Guid targetId,
        IReadOnlyList<string>? rights,
        CancellationToken cancellationToken)
    {
        var target = await RequireTargetAsync(targetId, cancellationToken);
        var actor = await LoadActorAsync(cancellationToken);
        var current = target.Role == UserRole.Manager
            ? rightsStore.ReadEnabledCodes(target.Id)
            : [];
        var next = ManagerRightsDelegation.Resolve(
            actor.Role,
            actor.Rights,
            actor.User.Id,
            target.Id,
            target.Role,
            current,
            rights);

        if (current.SequenceEqual(next, StringComparer.Ordinal))
            return MutationOutcome.Quiet(AdminUserMapper.ToDto(target, current), UserAdminText.RightsUnchanged);

        var granted = next.Except(current, StringComparer.Ordinal).ToArray();
        var revoked = current.Except(next, StringComparer.Ordinal).ToArray();
        var row = await rightsStore.GetAsync(target.Id, cancellationToken);
        if (row is null)
        {
            rightsStore.EnsureEmpty(target.Id);
            row = await rightsStore.GetAsync(target.Id, cancellationToken)
                ?? throw new NotFoundException(UserAdminText.UserNotFound);
        }

        return await sessionLock.ExecuteAsync(target.Id, async ct =>
        {
            await userRepository.ReloadAsync(target, ct);
            row.ReplaceCodes(next);
            var revokeSession = revoked.Length > 0;
            if (revokeSession)
                target.RevokeSessions();

            auditRepository.Stage(UserAdminAudit.RightsChanged(
                target.Id,
                actor.User.Id,
                granted,
                revoked,
                DateTime.UtcNow));

            if (revokeSession)
                await refreshTokenRepository.RevokeAllByUserIdAsync(target.Id, ct);

            await unitOfWork.SaveChangesAsync(ct);
            return new MutationOutcome(
                AdminUserMapper.ToDto(target, next),
                UserAdminText.RightsChanged,
                Publish: revokeSession,
                target.SessionVersion,
                target.IsBlocked);
        }, cancellationToken);
    }

    private void ApplyRightsRow(Guid userId, UserRole oldRole, UserRole newRole)
    {
        if (newRole == UserRole.Manager && oldRole != UserRole.Manager)
        {
            // Понижение администратора до менеджера — новый менеджер без прав, не набор «как было».
            rightsStore.Delete(userId);
            rightsStore.EnsureEmpty(userId);
        }
        else if (oldRole == UserRole.Manager && newRole != UserRole.Manager)
        {
            rightsStore.Delete(userId);
        }
    }

    private async Task<int> ReturnManagerBookingsAsync(User target, CancellationToken cancellationToken)
    {
        await FreezeManagerAccessAsync(target, cancellationToken);
        var operationId = target.PendingReturnOperationId!.Value;
        await CompleteReturnOperationAsync(target, operationId, cancellationToken);

        for (var pass = 1; pass < MaxReturnPasses; pass++)
        {
            if (await UnfinishedLeftAsync(target.Id, cancellationToken) == 0)
                return target.PendingReturnedCount;

            // Прежний идентификатор уже закрыт в Booking: новые заявки снимает новая операция.
            operationId = Guid.NewGuid();
            target.ReplacePendingReturnOperation(operationId);
            await CompleteReturnOperationAsync(target, operationId, cancellationToken);
        }

        if (await UnfinishedLeftAsync(target.Id, cancellationToken) == 0)
            return target.PendingReturnedCount;

        throw new ConflictException(UserAdminText.ReturnDidNotFinish);
    }

    private async Task FreezeManagerAccessAsync(User target, CancellationToken cancellationToken)
    {
        await sessionLock.ExecuteAsync(target.Id, async ct =>
        {
            await userRepository.ReloadAsync(target, ct);
            target.EnsurePendingReturnOperation();
            // Сессия гасится до возврата и на каждом повторе: иначе повторный вход снова даёт токен менеджера.
            target.RevokeSessions();
            await refreshTokenRepository.RevokeAllByUserIdAsync(target.Id, ct);

            await unitOfWork.SaveChangesAsync(ct);
            await unitOfWork.CommitCurrentAndContinueAsync(ct);
        }, cancellationToken);
        await PublishAsync(target.Id, target.SessionVersion, blocked: false, cancellationToken);
    }

    private async Task CompleteReturnOperationAsync(User target, Guid operationId, CancellationToken cancellationToken)
    {
        var returned = await ReturnOnceAsync(target, operationId, cancellationToken);
        target.RecordReturnedCount(operationId, returned);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await unitOfWork.CommitCurrentAndContinueAsync(cancellationToken);
    }

    private async Task<int> UnfinishedLeftAsync(Guid managerId, CancellationToken cancellationToken)
    {
        var left = await bookingQueue.CountUnfinishedByManagerAsync(managerId, cancellationToken);
        if (!left.Available)
            throw new ServiceUnavailableException(UserAdminText.BookingUnavailable);
        return left.Count;
    }

    private async Task<int> ReturnOnceAsync(User target, Guid operationId, CancellationToken cancellationToken)
    {
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await unitOfWork.CommitCurrentAndContinueAsync(cancellationToken);

        var result = await bookingQueue.ReturnManagerBookingsAsync(
            target.Id,
            operationId,
            currentUser.UserId,
            cancellationToken);
        if (!result.Available)
            throw new ServiceUnavailableException(UserAdminText.BookingUnavailable);

        return result.ReturnedCount;
    }

    private async Task<User> RequireTargetAsync(Guid targetId, CancellationToken cancellationToken)
    {
        var target = await userRepository.GetByIdAsync(targetId, cancellationToken);
        if (target is null)
            throw new NotFoundException(UserAdminText.UserNotFound);
        return target;
    }

    private async Task<ActorSnapshot> EnsureActorCanManageStaffAsync(CancellationToken cancellationToken)
    {
        var actor = await LoadActorAsync(cancellationToken);
        if (actor.Role == UserRole.Admin)
            return actor;
        if (actor.Role == UserRole.Manager && actor.Rights.Contains(ManagerRights.ManageStaff))
            return actor;
        throw new ForbiddenException(UserAdminText.ActorNotAdmin);
    }

    private async Task<ActorSnapshot> LoadActorAsync(CancellationToken cancellationToken)
    {
        var actor = await userRepository.GetByIdAsync(currentUser.UserId, cancellationToken);
        if (actor is null || actor.IsBlocked)
            throw new ForbiddenException(UserAdminText.ActorNotAdmin);

        var rights = actor.Role == UserRole.Admin
            ? ManagerRights.All
            : actor.Role == UserRole.Manager
                ? rightsStore.ReadEnabledCodes(actor.Id)
                : [];
        return new ActorSnapshot(actor, rights);
    }

    private void EnsureStaffTarget(ActorSnapshot actor, User target, UserRole? newRole, bool blocking)
    {
        if (actor.Role == UserRole.Admin)
            return;

        if (target.Role == UserRole.Admin || newRole == UserRole.Admin)
            throw new ForbiddenException(UserAdminText.ActorNotAdmin);

        // Право 8 блокирует менеджеров; клиента оно только назначает менеджером.
        if (blocking && target.Role != UserRole.Manager)
            throw new ForbiddenException(UserAdminText.ActorNotAdmin);

        if (target.Role == UserRole.Manager
            && ManagerRightsDelegation.IsSenior(rightsStore.ReadEnabledCodes(target.Id)))
            throw new ForbiddenException(UserAdminText.ActorNotAdmin);
    }

    private async Task<AdminUserDto> MapAsync(User user, CancellationToken cancellationToken)
    {
        var rights = user.Role == UserRole.Manager
            ? rightsStore.ReadEnabledCodes(user.Id)
            : [];
        await Task.CompletedTask;
        return AdminUserMapper.ToDto(user, rights);
    }

    private void EnsureSignedIn()
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId == Guid.Empty)
            throw new UnauthorizedException("User is not authenticated.");
    }

    private async Task PublishAsync(Guid userId, long version, bool blocked, CancellationToken cancellationToken)
    {
        var ttl = TimeSpan.FromMinutes(Math.Max(1, _jwtSettings.AccessTokenExpirationMinutes) + 2);
        for (var attempt = 1; attempt <= SessionPublishAttempts; attempt++)
        {
            try
            {
                await sessionRevocationStore.SetAsync(userId, version, blocked, ttl, cancellationToken);
                await sessionRevocationStore.PublishAsync(userId, cancellationToken);
                return;
            }
            catch (Exception exception)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Не удалось записать отзыв сессии {UserId}", userId);
                    return;
                }

                if (attempt == SessionPublishAttempts)
                {
                    logger.LogError(
                        exception,
                        "Не удалось записать отзыв сессии {UserId} после {Attempts} попыток",
                        userId,
                        attempt);
                    return;
                }

                await Task.Delay(SessionPublishRetryBaseDelay * attempt, CancellationToken.None);
            }
        }
    }

    private static bool RemovesActiveAdmin(User target, UserRole? newRole, bool blocking)
    {
        if (target.Role != UserRole.Admin || target.IsBlocked)
            return false;

        return blocking || (newRole is not null && newRole != UserRole.Admin);
    }

    private static bool TryParseRole(string role, out UserRole parsed)
    {
        try
        {
            parsed = UserRoleExtensions.FromString(role.Trim());
            return true;
        }
        catch (ArgumentException)
        {
            parsed = default;
            return false;
        }
    }

    private sealed record ActorSnapshot(User User, IReadOnlyList<string> Rights)
    {
        public UserRole Role => User.Role;
    }

    private sealed record MutationOutcome(
        AdminUserDto User,
        string Message,
        bool Publish,
        long Version,
        bool Blocked)
    {
        public static MutationOutcome Quiet(AdminUserDto user, string message) =>
            new(user, message, false, 0, false);
    }
}
