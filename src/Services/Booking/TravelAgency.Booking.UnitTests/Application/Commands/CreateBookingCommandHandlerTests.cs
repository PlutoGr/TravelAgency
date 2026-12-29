using Grpc.Core;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.Features.Bookings;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.DTOs.Requests;
using TravelAgency.Booking.Application.Exceptions;
using TravelAgency.Booking.Application.Features.Bookings.Commands.CreateBooking;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Domain.Interfaces;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.UnitTests.Application.Commands;

public class CreateBookingCommandHandlerTests
{
    private readonly Mock<ICurrentUserService> _currentUserMock = new();
    private readonly Mock<IBookingRepository> _bookingRepoMock = new();
    private readonly Mock<ICatalogGrpcClient> _catalogGrpcMock = new();
    private readonly Mock<ISupplierGrpcClient> _supplierGrpcMock = new();
    private readonly Mock<IOutboxMessageRepository> _outboxRepoMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<IIdentityGrpcClient> _identityGrpcMock = new();
    private readonly CreateBookingCommandHandler _handler;

    private static readonly Guid ClientId = Guid.NewGuid();
    private static readonly Guid TourId = Guid.NewGuid();

    public CreateBookingCommandHandlerTests()
    {
        _currentUserMock.Setup(u => u.UserId).Returns(ClientId);
        _currentUserMock.Setup(u => u.Role).Returns("Client");

        _catalogGrpcMock
            .Setup(c => c.GetTourSnapshotAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BookingTourSnapshotDto(TourId, "Tour", "Desc", 100m, "USD", 7, DateTime.UtcNow));

        _handler = new CreateBookingCommandHandler(
            _currentUserMock.Object,
            _bookingRepoMock.Object,
            _catalogGrpcMock.Object,
            _supplierGrpcMock.Object,
            _outboxRepoMock.Object,
            _unitOfWorkMock.Object,
            _identityGrpcMock.Object);
    }

    [Fact]
    public async Task Handle_WithValidRequest_ShouldCreateAndStageBooking()
    {
        var command = new CreateBookingCommand(new CreateBookingRequest(TourId, "comment"));

        var result = await _handler.Handle(command, CancellationToken.None);

        result.Should().NotBeNull();
        result.TourId.Should().Be(TourId);
        result.ClientId.Should().Be(ClientId);

        _bookingRepoMock.Verify(r => r.Stage(It.IsAny<BookingEntity>()), Times.Once);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WithValidRequest_ShouldReturnBookingDtoWithNewStatus()
    {
        var command = new CreateBookingCommand(new CreateBookingRequest(TourId, null));

        var result = await _handler.Handle(command, CancellationToken.None);

        result.Status.Should().Be(BookingStatus.New);
    }

    [Fact]
    public async Task Handle_WhenTourNotFound_ShouldPropagateNotFoundException()
    {
        _catalogGrpcMock
            .Setup(c => c.GetTourSnapshotAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new NotFoundException("Tour not found"));

        var command = new CreateBookingCommand(new CreateBookingRequest(TourId, null));
        var act = async () => await _handler.Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_WhenUnitOfWorkThrows_ShouldPropagateException()
    {
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB failure"));

        var command = new CreateBookingCommand(new CreateBookingRequest(TourId, null));
        var act = async () => await _handler.Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("DB failure");
    }

    [Fact]
    public async Task Handle_WhenClientHasPinnedManager_AssignsThatManagerAndWritesHistory()
    {
        var managerId = Guid.NewGuid();
        _bookingRepoMock
            .Setup(r => r.GetPreferredManagerIdAsync(ClientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(managerId);
        _identityGrpcMock
            .Setup(c => c.GetUserRoleAsync(managerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserRoleLookup(true, "Manager"));
        _identityGrpcMock
            .Setup(c => c.GetUserSummaryAsync(managerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserSummary(managerId.ToString(), "manager@example.com", "Test", "Manager", "Manager"));

        BookingEntity? staged = null;
        _bookingRepoMock
            .Setup(r => r.Stage(It.IsAny<BookingEntity>()))
            .Callback<BookingEntity>(booking => staged = booking);

        var result = await _handler.Handle(
            new CreateBookingCommand(new CreateBookingRequest(TourId, null)),
            CancellationToken.None);

        staged.Should().NotBeNull();
        staged!.AssignedManagerId.Should().Be(managerId);
        staged.AssignmentHistory.Should().ContainSingle();
        staged.AssignmentHistory.Single().NewManagerId.Should().Be(managerId);
        staged.AssignmentHistory.Single().PreviousManagerId.Should().BeNull();
        result.AssignedManagerId.Should().Be(managerId);
        result.AssignedManagerName.Should().Be("Test Manager");
        result.AssignmentHistory.Should().BeNull();

        _outboxRepoMock.Verify(
            r => r.Stage(It.Is<OutboxMessage>(m => m.EventType == "BookingManagerAssigned")),
            Times.Once);
    }

    [Fact]
    public async Task Handle_WhenClientHasNoPinnedManager_LeavesBookingInQueue()
    {
        _bookingRepoMock
            .Setup(r => r.GetPreferredManagerIdAsync(ClientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid?)null);

        BookingEntity? staged = null;
        _bookingRepoMock
            .Setup(r => r.Stage(It.IsAny<BookingEntity>()))
            .Callback<BookingEntity>(booking => staged = booking);

        var result = await _handler.Handle(
            new CreateBookingCommand(new CreateBookingRequest(TourId, null)),
            CancellationToken.None);

        staged.Should().NotBeNull();
        staged!.AssignedManagerId.Should().BeNull();
        staged.AssignedAt.Should().BeNull();
        staged.AssignmentHistory.Should().BeEmpty();
        result.AssignedManagerId.Should().BeNull();

        _outboxRepoMock.Verify(
            r => r.Stage(It.Is<OutboxMessage>(m => m.EventType == "BookingManagerAssigned")),
            Times.Never);
    }

    [Fact]
    public async Task Handle_WhenPinnedUserIsNotManager_LeavesBookingInQueue()
    {
        var managerId = Guid.NewGuid();
        _bookingRepoMock
            .Setup(r => r.GetPreferredManagerIdAsync(ClientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(managerId);
        _identityGrpcMock
            .Setup(c => c.GetUserRoleAsync(managerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserRoleLookup(true, "Client"));

        BookingEntity? staged = null;
        _bookingRepoMock
            .Setup(r => r.Stage(It.IsAny<BookingEntity>()))
            .Callback<BookingEntity>(booking => staged = booking);

        var result = await _handler.Handle(
            new CreateBookingCommand(new CreateBookingRequest(TourId, null)),
            CancellationToken.None);

        staged.Should().NotBeNull();
        staged!.AssignedManagerId.Should().BeNull();
        staged.AssignmentHistory.Should().BeEmpty();
        result.AssignedManagerId.Should().BeNull();

        _outboxRepoMock.Verify(
            r => r.Stage(It.Is<OutboxMessage>(m => m.EventType == "BookingManagerAssigned")),
            Times.Never);
    }

    [Fact]
    public async Task Handle_WhenPinnedUserIsMissing_LeavesBookingInQueue()
    {
        var managerId = Guid.NewGuid();
        _bookingRepoMock
            .Setup(r => r.GetPreferredManagerIdAsync(ClientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(managerId);
        _identityGrpcMock
            .Setup(c => c.GetUserRoleAsync(managerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserRoleLookup(false, string.Empty));

        BookingEntity? staged = null;
        _bookingRepoMock
            .Setup(r => r.Stage(It.IsAny<BookingEntity>()))
            .Callback<BookingEntity>(booking => staged = booking);

        var result = await _handler.Handle(
            new CreateBookingCommand(new CreateBookingRequest(TourId, null)),
            CancellationToken.None);

        staged!.AssignedManagerId.Should().BeNull();
        staged.AssignmentHistory.Should().BeEmpty();
        result.AssignedManagerId.Should().BeNull();
        _outboxRepoMock.Verify(
            r => r.Stage(It.Is<OutboxMessage>(m => m.EventType == "BookingManagerAssigned")),
            Times.Never);
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.Internal)]
    public async Task Handle_WhenIdentityTransportFails_DoesNotStageBooking(StatusCode statusCode)
    {
        var managerId = Guid.NewGuid();
        _bookingRepoMock
            .Setup(r => r.GetPreferredManagerIdAsync(ClientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(managerId);
        _identityGrpcMock
            .Setup(c => c.GetUserRoleAsync(managerId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RpcException(new Status(statusCode, "identity down")));

        var act = async () => await _handler.Handle(
            new CreateBookingCommand(new CreateBookingRequest(TourId, null)),
            CancellationToken.None);

        var exception = await act.Should().ThrowAsync<RpcException>();
        exception.Which.StatusCode.Should().Be(statusCode);
        _bookingRepoMock.Verify(r => r.Stage(It.IsAny<BookingEntity>()), Times.Never);
        _outboxRepoMock.Verify(r => r.Stage(It.IsAny<OutboxMessage>()), Times.Never);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Tk1_Create_StoresTourSnapshotAndBookingCreatedPayload()
    {
        var takenAt = new DateTime(2026, 3, 2, 12, 0, 0, DateTimeKind.Utc);
        _catalogGrpcMock
            .Setup(c => c.GetTourSnapshotAsync(TourId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BookingTourSnapshotDto(
                TourId, "Анталья, 7 ночей", "Море", 100m, "USD", 7, takenAt));

        BookingEntity? staged = null;
        OutboxMessage? created = null;
        _bookingRepoMock
            .Setup(r => r.Stage(It.IsAny<BookingEntity>()))
            .Callback<BookingEntity>(booking => staged = booking);
        _outboxRepoMock
            .Setup(r => r.Stage(It.Is<OutboxMessage>(m => m.EventType == BookingCreatedPayload.EventType)))
            .Callback<OutboxMessage>(message => created = message);

        await _handler.Handle(new CreateBookingCommand(new CreateBookingRequest(TourId, null)), CancellationToken.None);

        staged.Should().NotBeNull();
        staged!.TourTitleSnapshot.Should().Be("Анталья, 7 ночей");
        staged.TourDurationDaysSnapshot.Should().Be(7);

        created.Should().NotBeNull();
        created!.Status.Should().Be(OutboxMessageStatus.Pending);
        var body = BookingCreatedPayload.Read(created.Payload);
        body.BookingId.Should().Be(staged.Id);
        body.ClientId.Should().Be(ClientId);
        body.TourId.Should().Be(TourId);
        body.TourTitle.Should().Be("Анталья, 7 ночей");
        body.DurationDays.Should().Be(7);
        body.CreatedAt.Should().Be(staged.CreatedAt);

        _outboxRepoMock.Verify(
            r => r.Stage(It.Is<OutboxMessage>(m => m.EventType == BookingCreatedPayload.EventType)),
            Times.Once);
    }

    [Fact]
    public async Task Tk2_LaterCatalogChange_DoesNotRewriteStoredSnapshot()
    {
        var takenAt = new DateTime(2026, 3, 2, 12, 0, 0, DateTimeKind.Utc);
        _catalogGrpcMock
            .Setup(c => c.GetTourSnapshotAsync(TourId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BookingTourSnapshotDto(
                TourId, "Анталья, 7 ночей", "Море", 100m, "USD", 7, takenAt));

        BookingEntity? staged = null;
        OutboxMessage? created = null;
        _bookingRepoMock
            .Setup(r => r.Stage(It.IsAny<BookingEntity>()))
            .Callback<BookingEntity>(booking => staged = booking);
        _outboxRepoMock
            .Setup(r => r.Stage(It.Is<OutboxMessage>(m => m.EventType == BookingCreatedPayload.EventType)))
            .Callback<OutboxMessage>(message => created = message);

        await _handler.Handle(new CreateBookingCommand(new CreateBookingRequest(TourId, null)), CancellationToken.None);

        _catalogGrpcMock
            .Setup(c => c.GetTourSnapshotAsync(TourId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BookingTourSnapshotDto(
                TourId, "Новое название", "Море", 100m, "USD", 10, takenAt));

        staged!.TourTitleSnapshot.Should().Be("Анталья, 7 ночей");
        staged.TourDurationDaysSnapshot.Should().Be(7);
        BookingCreatedPayload.Read(created!.Payload).TourTitle.Should().Be("Анталья, 7 ночей");
        _catalogGrpcMock.Verify(c => c.GetTourSnapshotAsync(TourId, It.IsAny<CancellationToken>()), Times.Once);
    }
}
