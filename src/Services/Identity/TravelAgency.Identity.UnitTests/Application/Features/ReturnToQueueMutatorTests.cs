using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Application.Features.Admin;
using TravelAgency.Identity.Application.Interfaces;
using TravelAgency.Identity.Application.Settings;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.UnitTests.Application.Features;

public class ReturnToQueueMutatorTests
{
    private readonly Mock<ICurrentUserService> _current = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IUserAdminAuditRepository> _audit = new();
    private readonly Mock<IRefreshTokenRepository> _refresh = new();
    private readonly Mock<ISessionRevocationStore> _sessions = new();
    private readonly Mock<IBookingQueueClient> _booking = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly UserAdminMutator _mutator;
    private readonly Guid _actorId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    public ReturnToQueueMutatorTests()
    {
        _current.Setup(c => c.IsAuthenticated).Returns(true);
        _current.Setup(c => c.UserId).Returns(_actorId);
        _users.Setup(r => r.CountActiveAdminsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(2);
        _refresh.Setup(r => r.RevokeAllByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _sessions.Setup(s => s.SetAsync(
                It.IsAny<Guid>(), It.IsAny<long>(), It.IsAny<bool>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _sessions.Setup(s => s.PublishAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        _booking.Setup(b => b.ReturnManagerBookingsAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BookingReturnRead.Ok(2));
        _booking.Setup(b => b.CountUnfinishedByManagerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BookingCountRead.Ok(0));
        _users.Setup(r => r.ReloadAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _mutator = new UserAdminMutator(
            _current.Object,
            _users.Object,
            Mock.Of<IManagerRightsStore>(),
            _audit.Object,
            _refresh.Object,
            new ImmediateLock(),
            new ImmediateSessionLock(),
            _unitOfWork.Object,
            _sessions.Object,
            _booking.Object,
            Options.Create(new JwtSettings { AccessTokenExpirationMinutes = 15 }),
            NullLogger<UserAdminMutator>.Instance);
    }

    [Fact]
    public async Task DemoteManager_ReturnsBookings_AndWritesQueueAudit()
    {
        var manager = User.Create("manager-return@example.com", "hash", "Мария", "Иванова", null, UserRole.Manager);
        SetupUsers(manager);

        var result = await _mutator.ChangeRoleAsync(manager.Id, "Client", CancellationToken.None);

        result.User.Role.Should().Be("Client");
        manager.PendingReturnOperationId.Should().BeNull();
        _booking.Verify(
            b => b.ReturnManagerBookingsAsync(manager.Id, It.IsAny<Guid>(), _actorId, It.IsAny<CancellationToken>()),
            Times.Once);
        _audit.Verify(
            a => a.Stage(It.Is<UserAdminAudit>(entry =>
                entry.Action == UserAdminAudit.ActionBookingsReturnedToQueue
                && entry.Reason == "возвращено в очередь: 2 заявок")),
            Times.Once);
        manager.SessionVersion.Should().Be(2);
        _sessions.Verify(
            s => s.PublishAsync(manager.Id, It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
    }

    [Fact]
    public async Task DemoteManager_RevokesSessionBeforeReturningBookings()
    {
        var manager = User.Create("manager-freeze@example.com", "hash", "Мария", "Иванова", null, UserRole.Manager);
        SetupUsers(manager);
        _booking.Setup(b => b.ReturnManagerBookingsAsync(
                manager.Id, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                manager.SessionVersion.Should().Be(1);
                return BookingReturnRead.Ok(2);
            });

        await _mutator.ChangeRoleAsync(manager.Id, "Client", CancellationToken.None);

        manager.Role.Should().Be(UserRole.Client);
        manager.SessionVersion.Should().Be(2);
    }

    [Fact]
    public async Task BlockManager_ReturnsBookings_ClientBlockDoesNotCallBooking()
    {
        var manager = User.Create("manager-block-return@example.com", "hash", "Мария", "Иванова", null, UserRole.Manager);
        SetupUsers(manager);

        await _mutator.BlockAsync(manager.Id, "проверка", CancellationToken.None);

        manager.IsBlocked.Should().BeTrue();
        manager.SessionVersion.Should().Be(2);
        _booking.Verify(
            b => b.ReturnManagerBookingsAsync(manager.Id, It.IsAny<Guid>(), _actorId, It.IsAny<CancellationToken>()),
            Times.Once);

        var client = User.Create("client-block-return@example.com", "hash", "Иван", "Петров", null);
        SetupUsers(client);
        await _mutator.BlockAsync(client.Id, "спам", CancellationToken.None);

        _booking.Verify(
            b => b.ReturnManagerBookingsAsync(client.Id, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task PromoteManagerToAdmin_DoesNotReturnBookings()
    {
        var manager = User.Create("manager-promote@example.com", "hash", "Мария", "Иванова", null, UserRole.Manager);
        SetupUsers(manager);

        await _mutator.ChangeRoleAsync(manager.Id, "Admin", CancellationToken.None);

        _booking.Verify(
            b => b.ReturnManagerBookingsAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task PromoteManager_AfterFailedReturn_ClearsPendingReturn()
    {
        var manager = User.Create("manager-promote-pending@example.com", "hash", "Мария", "Иванова", null, UserRole.Manager);
        manager.EnsurePendingReturnOperation();
        SetupUsers(manager);

        var result = await _mutator.ChangeRoleAsync(manager.Id, "Admin", CancellationToken.None);

        result.User.Role.Should().Be("Admin");
        manager.PendingReturnOperationId.Should().BeNull();
        _booking.Verify(
            b => b.ReturnManagerBookingsAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task BookingUnavailable_LeavesRoleAndBlockUnchanged()
    {
        var manager = User.Create("manager-down@example.com", "hash", "Мария", "Иванова", null, UserRole.Manager);
        SetupUsers(manager);
        _booking.Setup(b => b.ReturnManagerBookingsAsync(
                manager.Id, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BookingReturnRead.Unavailable());

        var demote = async () => await _mutator.ChangeRoleAsync(manager.Id, "Client", CancellationToken.None);
        await demote.Should().ThrowAsync<ServiceUnavailableException>().WithMessage(UserAdminText.BookingUnavailable);
        manager.Role.Should().Be(UserRole.Manager);
        manager.PendingReturnOperationId.Should().NotBeNull();

        var block = async () => await _mutator.BlockAsync(manager.Id, "проверка", CancellationToken.None);
        await block.Should().ThrowAsync<ServiceUnavailableException>().WithMessage(UserAdminText.BookingUnavailable);
        manager.IsBlocked.Should().BeFalse();
    }

    [Fact]
    public async Task Retry_ReusesPendingOperationId()
    {
        var manager = User.Create("manager-retry@example.com", "hash", "Мария", "Иванова", null, UserRole.Manager);
        SetupUsers(manager);
        var seen = new List<Guid>();
        _booking.Setup(b => b.ReturnManagerBookingsAsync(
                manager.Id, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid operationId, Guid _, CancellationToken _) =>
            {
                seen.Add(operationId);
                return seen.Count == 1 ? BookingReturnRead.Unavailable() : BookingReturnRead.Ok(2);
            });

        var first = async () => await _mutator.ChangeRoleAsync(manager.Id, "Client", CancellationToken.None);
        await first.Should().ThrowAsync<ServiceUnavailableException>();
        var pending = manager.PendingReturnOperationId;
        pending.Should().NotBeNull();

        var second = await _mutator.ChangeRoleAsync(manager.Id, "Client", CancellationToken.None);

        second.User.Role.Should().Be("Client");
        seen.Should().Equal(pending!.Value, pending.Value);
        manager.PendingReturnOperationId.Should().BeNull();
    }

    [Fact]
    public async Task Retry_ReturnsBookingsAssignedAfterCompletedOperation()
    {
        var manager = User.Create("manager-leftover@example.com", "hash", "Мария", "Иванова", null, UserRole.Manager);
        manager.EnsurePendingReturnOperation();
        SetupUsers(manager);
        var returns = 0;
        _booking.Setup(b => b.ReturnManagerBookingsAsync(
                manager.Id, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                returns++;
                return BookingReturnRead.Ok(returns == 1 ? 2 : 1);
            });
        _booking.Setup(b => b.CountUnfinishedByManagerAsync(manager.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => BookingCountRead.Ok(returns == 1 ? 1 : 0));

        var result = await _mutator.ChangeRoleAsync(manager.Id, "Client", CancellationToken.None);

        result.User.Role.Should().Be("Client");
        _booking.Verify(
            b => b.ReturnManagerBookingsAsync(manager.Id, It.IsAny<Guid>(), _actorId, It.IsAny<CancellationToken>()),
            Times.Exactly(2));
        _audit.Verify(
            a => a.Stage(It.Is<UserAdminAudit>(entry =>
                entry.Action == UserAdminAudit.ActionBookingsReturnedToQueue
                && entry.Reason == "возвращено в очередь: 3 заявок")),
            Times.Once);
    }

    [Fact]
    public async Task Retry_AfterSecondOperationFails_AuditsSumOfBothReturns()
    {
        var manager = User.Create("manager-sum@example.com", "hash", "Мария", "Иванова", null, UserRole.Manager);
        SetupUsers(manager);
        var returns = 0;
        _booking.Setup(b => b.ReturnManagerBookingsAsync(
                manager.Id, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                returns++;
                return returns switch
                {
                    1 => BookingReturnRead.Ok(2),
                    2 => BookingReturnRead.Unavailable(),
                    _ => BookingReturnRead.Ok(1)
                };
            });
        _booking.Setup(b => b.CountUnfinishedByManagerAsync(manager.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => BookingCountRead.Ok(returns < 3 ? 1 : 0));

        var first = async () => await _mutator.ChangeRoleAsync(manager.Id, "Client", CancellationToken.None);
        await first.Should().ThrowAsync<ServiceUnavailableException>().WithMessage(UserAdminText.BookingUnavailable);
        manager.Role.Should().Be(UserRole.Manager);
        manager.PendingReturnedCount.Should().Be(2);

        var second = await _mutator.ChangeRoleAsync(manager.Id, "Client", CancellationToken.None);

        second.User.Role.Should().Be("Client");
        _audit.Verify(
            a => a.Stage(It.Is<UserAdminAudit>(entry =>
                entry.Action == UserAdminAudit.ActionBookingsReturnedToQueue
                && entry.Reason == "возвращено в очередь: 3 заявок")),
            Times.Once);
        manager.PendingReturnOperationId.Should().BeNull();
        manager.PendingReturnedCount.Should().Be(0);
    }

    [Fact]
    public async Task ReturnLoop_WhenUnfinishedStayAssigned_StopsAndLeavesRoleUnchanged()
    {
        var manager = User.Create("manager-loop@example.com", "hash", "Мария", "Иванова", null, UserRole.Manager);
        SetupUsers(manager);
        _booking.Setup(b => b.ReturnManagerBookingsAsync(
                manager.Id, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BookingReturnRead.Ok(1));
        _booking.Setup(b => b.CountUnfinishedByManagerAsync(manager.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BookingCountRead.Ok(1));

        var demote = async () => await _mutator.ChangeRoleAsync(manager.Id, "Client", CancellationToken.None);

        await demote.Should().ThrowAsync<ConflictException>().WithMessage(UserAdminText.ReturnDidNotFinish);
        manager.Role.Should().Be(UserRole.Manager);
        manager.IsBlocked.Should().BeFalse();
        _booking.Verify(
            b => b.ReturnManagerBookingsAsync(manager.Id, It.IsAny<Guid>(), _actorId, It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

    private void SetupUsers(User target)
    {
        var actor = User.Create("actor-return@example.com", "hash", "Админ", "Второй", null, UserRole.Admin, _actorId);
        _users.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => id == target.Id ? target : actor);
    }

    private sealed class ImmediateLock : IUserAdminLock
    {
        public Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
            action(cancellationToken);
    }

    private sealed class ImmediateSessionLock : IUserSessionLock
    {
        public Task<T> ExecuteAsync<T>(Guid userId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
            action(cancellationToken);

        public Task ExecuteAsync(Guid userId, Func<CancellationToken, Task> action, CancellationToken cancellationToken) =>
            action(cancellationToken);
    }
}
