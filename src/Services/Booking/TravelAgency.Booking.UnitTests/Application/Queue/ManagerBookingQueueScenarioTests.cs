using Moq;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.Features.Bookings;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Domain.Interfaces;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.UnitTests.Application.Queue;

public class ManagerBookingQueueScenarioTests
{
    private static readonly Guid ClientId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ManagerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid ActorId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid TourId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly Guid OperationId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

    [Fact]
    public async Task Return_UnfinishedOnly_WritesJournal_AndRepeatReturnsSameCount()
    {
        var unfinished = BookingEntity.Create(ClientId, TourId, null, ManagerId);
        unfinished.TransitionTo(BookingStatus.InProgress, ManagerId);
        var closed = ClosedBooking();
        var bookings = new List<BookingEntity> { unfinished };
        var store = new MemoryReturnStore();
        var outbox = new Mock<IOutboxMessageRepository>();
        var repo = Repo(bookings, closed);
        var queue = new ManagerBookingQueue(repo.Object, store, outbox.Object, UnitOfWork());

        var first = await queue.ReturnToQueueAsync(ManagerId, OperationId, ActorId);

        first.Should().Be(1);
        unfinished.AssignedManagerId.Should().BeNull();
        closed.AssignedManagerId.Should().Be(ManagerId);
        outbox.Verify(
            row => row.Stage(It.Is<OutboxMessage>(message => message.EventType == "BookingManagerAssigned")),
            Times.Once);

        unfinished.AssignManager(ManagerId, ManagerId, null, null);
        var second = await queue.ReturnToQueueAsync(ManagerId, OperationId, ActorId);

        second.Should().Be(1);
        unfinished.AssignedManagerId.Should().Be(ManagerId);
        store.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Count_UnfinishedManagerAndQueue_IgnoreClosed()
    {
        var assigned = BookingEntity.Create(ClientId, TourId, null, ManagerId);
        var queued = BookingEntity.Create(ClientId, TourId, null);
        var closed = ClosedBooking();
        var repo = new Mock<IBookingRepository>();
        repo.Setup(r => r.CountUnfinishedByManagerAsync(ManagerId, It.IsAny<CancellationToken>())).ReturnsAsync(1);
        repo.Setup(r => r.CountUnfinishedQueueAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        var queue = new ManagerBookingQueue(repo.Object, new MemoryReturnStore(), Mock.Of<IOutboxMessageRepository>(), UnitOfWork());

        (await queue.CountUnfinishedByManagerAsync(ManagerId)).Should().Be(1);
        (await queue.CountUnfinishedQueueAsync()).Should().Be(1);
        assigned.AssignedManagerId.Should().Be(ManagerId);
        queued.AssignedManagerId.Should().BeNull();
        closed.Status.Should().Be(BookingStatus.Closed);
    }

    private static BookingEntity ClosedBooking()
    {
        var booking = BookingEntity.Create(ClientId, TourId, null, ManagerId);
        booking.TransitionTo(BookingStatus.InProgress, ManagerId);
        booking.AddProposal(
            ManagerId,
            new TravelAgency.Booking.Domain.ValueObjects.TourSnapshot(
                TourId, "Тур", "Описание", 1000m, "USD", 7, new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc)),
            null);
        booking.TransitionTo(BookingStatus.ProposalSent, ManagerId);
        booking.ConfirmProposal(booking.Proposals.Single().Id);
        booking.TransitionTo(BookingStatus.Closed, ManagerId);
        return booking;
    }

    private static Mock<IBookingRepository> Repo(List<BookingEntity> unfinished, BookingEntity closed)
    {
        var repo = new Mock<IBookingRepository>();
        repo.Setup(r => r.ListUnfinishedByManagerAsync(ManagerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => unfinished.Where(item => item.AssignedManagerId == ManagerId).ToList());
        return repo;
    }

    private static IUnitOfWork UnitOfWork()
    {
        var unit = new Mock<IUnitOfWork>();
        unit.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        return unit.Object;
    }

    private sealed class MemoryReturnStore : IManagerBookingReturnStore
    {
        public List<ManagerBookingReturn> Items { get; } = [];

        public Task<ManagerBookingReturn?> GetAsync(Guid operationId, CancellationToken ct = default) =>
            Task.FromResult(Items.FirstOrDefault(item => item.OperationId == operationId));

        public void Stage(ManagerBookingReturn entry) => Items.Add(entry);
    }
}
