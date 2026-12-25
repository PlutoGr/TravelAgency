using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Domain.Exceptions;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.UnitTests.Domain;

public class BookingReturnToQueueTests
{
    private static readonly Guid ClientId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ManagerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid ActorId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid TourId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");

    [Theory]
    [InlineData(BookingStatus.New)]
    [InlineData(BookingStatus.InProgress)]
    [InlineData(BookingStatus.ProposalSent)]
    [InlineData(BookingStatus.Confirmed)]
    public void ReturnToQueue_UnfinishedAssigned_ClearsManagerAndWritesHistory(BookingStatus status)
    {
        var booking = Assigned(status);

        var changed = booking.ReturnToQueue(ActorId);

        changed.Should().BeTrue();
        booking.AssignedManagerId.Should().BeNull();
        booking.AssignedAt.Should().BeNull();
        booking.AssignmentHistory.Should().Contain(entry =>
            entry.PreviousManagerId == ManagerId && entry.NewManagerId == null && entry.ChangedByUserId == ActorId);
    }

    [Theory]
    [InlineData(BookingStatus.Closed)]
    [InlineData(BookingStatus.Cancelled)]
    public void ReturnToQueue_Finished_ThrowsAndKeepsManager(BookingStatus status)
    {
        var booking = Assigned(status);

        var act = () => booking.ReturnToQueue(ActorId);

        act.Should().Throw<BookingDomainException>();
        booking.AssignedManagerId.Should().Be(ManagerId);
    }

    private static BookingEntity Assigned(BookingStatus status)
    {
        var booking = BookingEntity.Create(ClientId, TourId, null, ManagerId);
        if (status is BookingStatus.New)
            return booking;

        booking.TransitionTo(BookingStatus.InProgress, ManagerId);
        if (status is BookingStatus.InProgress)
            return booking;

        booking.AddProposal(
            ManagerId,
            new TravelAgency.Booking.Domain.ValueObjects.TourSnapshot(
                TourId, "Тур", "Описание", 1000m, "USD", 7, new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc)),
            null);
        booking.TransitionTo(BookingStatus.ProposalSent, ManagerId);
        if (status is BookingStatus.ProposalSent)
            return booking;

        booking.ConfirmProposal(booking.Proposals.Single().Id);
        if (status is BookingStatus.Confirmed)
            return booking;

        if (status is BookingStatus.Closed)
            booking.TransitionTo(BookingStatus.Closed, ManagerId);
        else
            booking.TransitionTo(BookingStatus.Cancelled, ClientId);

        return booking;
    }
}
