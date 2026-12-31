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
    private readonly Mock<ISupplierGrpcClient> _supplierGrpcMock = new();
    private readonly Mock<IOutboxMessageRepository> _outboxRepoMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<IIdentityGrpcClient> _identityGrpcMock = new();
    private readonly CreateBookingCommandHandler _handler;

    private static readonly Guid ClientId = Guid.NewGuid();
    private static readonly Guid OfferId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    public CreateBookingCommandHandlerTests()
    {
        _currentUserMock.Setup(u => u.UserId).Returns(ClientId);
        _currentUserMock.Setup(u => u.Role).Returns("Client");

        _supplierGrpcMock
            .Setup(s => s.GetOfferSnapshotAsync(
                It.IsAny<Guid>(), true, It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid offerId, bool _, int adults, IReadOnlyList<int> childAges, CancellationToken _) =>
                OfferSnapshotResult.Ok(Snapshot(offerId, adults, childAges)));

        _handler = new CreateBookingCommandHandler(
            _currentUserMock.Object,
            _bookingRepoMock.Object,
            _supplierGrpcMock.Object,
            _outboxRepoMock.Object,
            _unitOfWorkMock.Object,
            _identityGrpcMock.Object);
    }

    private static CreateBookingRequest OfferRequest(string? comment = "comment") =>
        new(Comment: comment, OfferId: OfferId, Party: new BookingPartyRequest(2, []));

    private static OfferSnapshotData Snapshot(Guid offerId, int adults, IReadOnlyList<int> childAges) =>
        new(
            1, offerId,
            new OfferHotelData(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Отель TR 1", "Турция", "Анталья", 5),
            "Москва", new DateOnly(2026, 3, 24), new DateOnly(2026, 3, 31), 7, adults, childAges,
            "Стандарт", "AI", "Всё включено", true, [], "91000", null, null, [],
            "available", "available", true, true, "2026-03-10T10:00:00.0000000Z", "2026-03-10T10:00:00.0000000Z",
            new OfferStaffData("scenario", "Сценарий поиска", "OP1", "Оператор Альфа", "ref-op1-a", null));

    [Fact]
    public async Task Handle_WithValidRequest_ShouldCreateAndStageBooking()
    {
        var result = await _handler.Handle(new CreateBookingCommand(OfferRequest()), CancellationToken.None);

        result.Should().NotBeNull();
        result.TourId.Should().BeNull();
        result.ClientId.Should().Be(ClientId);
        result.Subject!.Kind.Should().Be("offer");
        result.Subject.Title.Should().Be("Отель TR 1");

        _bookingRepoMock.Verify(r => r.Stage(It.IsAny<BookingEntity>()), Times.Once);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WithValidRequest_ShouldReturnBookingDtoWithNewStatus()
    {
        var result = await _handler.Handle(new CreateBookingCommand(OfferRequest(null)), CancellationToken.None);

        result.Status.Should().Be(BookingStatus.New);
    }

    [Fact]
    public async Task Handle_WhenOfferExpired_ShouldThrowConflict()
    {
        _supplierGrpcMock
            .Setup(s => s.GetOfferSnapshotAsync(
                OfferId, true, It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OfferSnapshotResult.Expired());

        var act = async () => await _handler.Handle(new CreateBookingCommand(OfferRequest(null)), CancellationToken.None);

        await act.Should().ThrowAsync<ConflictException>();
    }

    [Fact]
    public async Task Handle_WhenUnitOfWorkThrows_ShouldPropagateException()
    {
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB failure"));

        var act = async () => await _handler.Handle(new CreateBookingCommand(OfferRequest(null)), CancellationToken.None);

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
            new CreateBookingCommand(OfferRequest(null)),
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
            new CreateBookingCommand(OfferRequest(null)),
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
            new CreateBookingCommand(OfferRequest(null)),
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
            new CreateBookingCommand(OfferRequest(null)),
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
            new CreateBookingCommand(OfferRequest(null)),
            CancellationToken.None);

        var exception = await act.Should().ThrowAsync<RpcException>();
        exception.Which.StatusCode.Should().Be(statusCode);
        _bookingRepoMock.Verify(r => r.Stage(It.IsAny<BookingEntity>()), Times.Never);
        _outboxRepoMock.Verify(r => r.Stage(It.IsAny<OutboxMessage>()), Times.Never);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Tk1_Create_StoresOfferSnapshotAndBookingCreatedPayload()
    {
        BookingEntity? staged = null;
        OutboxMessage? created = null;
        _bookingRepoMock
            .Setup(r => r.Stage(It.IsAny<BookingEntity>()))
            .Callback<BookingEntity>(booking => staged = booking);
        _outboxRepoMock
            .Setup(r => r.Stage(It.Is<OutboxMessage>(m => m.EventType == BookingCreatedPayload.EventType)))
            .Callback<OutboxMessage>(message => created = message);

        await _handler.Handle(new CreateBookingCommand(OfferRequest(null)), CancellationToken.None);

        staged.Should().NotBeNull();
        staged!.OfferSnapshot.Should().NotBeNull();
        staged.OfferSnapshot!.Title.Should().Be("Отель TR 1");
        staged.SubjectKind.Should().Be(SubjectKinds.Offer);

        created.Should().NotBeNull();
        created!.Status.Should().Be(OutboxMessageStatus.Pending);
        var body = BookingCreatedPayload.Read(created.Payload);
        body.BookingId.Should().Be(staged.Id);
        body.ClientId.Should().Be(ClientId);
        body.TourTitle.Should().Be("Отель TR 1");
        body.CreatedAt.Should().Be(staged.CreatedAt);

        _outboxRepoMock.Verify(
            r => r.Stage(It.Is<OutboxMessage>(m => m.EventType == BookingCreatedPayload.EventType)),
            Times.Once);
        _supplierGrpcMock.Verify(
            s => s.GetOfferSnapshotAsync(OfferId, true, 2, It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_TourIdOnly_DoesNotCreateBooking()
    {
        var act = async () => await _handler.Handle(
            new CreateBookingCommand(new CreateBookingRequest(Guid.NewGuid(), null)),
            CancellationToken.None);

        await act.Should().ThrowAsync<AppValidationException>();
        _bookingRepoMock.Verify(r => r.Stage(It.IsAny<BookingEntity>()), Times.Never);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
