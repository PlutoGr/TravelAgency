using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Booking.Application.Features.Bookings;
using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Infrastructure.Persistence;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.IntegrationTests.Bookings;

public class BookingReturnQueueTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly Guid ClientId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ManagerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid ActorId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid TourId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly Guid OperationId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

    private readonly CustomWebApplicationFactory _factory;

    public BookingReturnQueueTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _factory.EnsureDbCreated();
    }

    [Fact]
    public async Task Return_UnfinishedToQueue_RepeatKeepsSameCount_ClosedStaysAssigned()
    {
        var unfinished = BookingEntity.Create(ClientId, TourId, null, ManagerId);
        var closed = ClosedBooking();
        var queued = BookingEntity.Create(Guid.NewGuid(), TourId, null);

        _factory.UseDbContext(db =>
        {
            db.Bookings.AddRange(unfinished, closed, queued);
            db.SaveChanges();
        });

        using var scope = _factory.Services.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IManagerBookingQueue>();

        (await queue.CountUnfinishedByManagerAsync(ManagerId)).Should().Be(1);
        (await queue.CountUnfinishedQueueAsync()).Should().Be(1);

        var first = await queue.ReturnToQueueAsync(ManagerId, OperationId, ActorId);
        first.Should().Be(1);

        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var storedUnfinished = await db.Bookings.Include(b => b.AssignmentHistory)
            .SingleAsync(b => b.Id == unfinished.Id);
        storedUnfinished.AssignedManagerId.Should().BeNull();
        storedUnfinished.AssignmentHistory.Should().Contain(entry => entry.NewManagerId == null);

        var storedClosed = await db.Bookings.SingleAsync(b => b.Id == closed.Id);
        storedClosed.AssignedManagerId.Should().Be(ManagerId);

        storedUnfinished.AssignManager(ManagerId, ManagerId, null, null);
        await db.SaveChangesAsync();

        var second = await queue.ReturnToQueueAsync(ManagerId, OperationId, ActorId);
        second.Should().Be(1);
        (await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == unfinished.Id))
            .AssignedManagerId.Should().Be(ManagerId);
        (await db.ManagerBookingReturns.CountAsync()).Should().Be(1);
        (await queue.CountUnfinishedQueueAsync()).Should().Be(1);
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
}
