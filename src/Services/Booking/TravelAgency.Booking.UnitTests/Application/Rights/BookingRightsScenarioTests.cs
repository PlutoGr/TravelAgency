using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.DTOs.Requests;
using TravelAgency.Booking.Application.Exceptions;
using TravelAgency.Booking.Application.Features.Bookings.Commands.AssignManager;
using TravelAgency.Booking.Application.Features.Bookings.Commands.ChangeBookingStatus;
using TravelAgency.Booking.Application.Features.Bookings.Commands.ConfirmProposal;
using TravelAgency.Booking.Application.Features.Bookings.Commands.CreateBooking;
using TravelAgency.Booking.Application.Features.Bookings.Commands.CreateProposal;
using TravelAgency.Booking.Application.Features.Bookings.Commands.TakeBooking;
using TravelAgency.Booking.Application.Features.Bookings.Queries.GetBookingById;
using TravelAgency.Booking.Application.Features.Bookings.Queries.GetManagerBookings;
using TravelAgency.Booking.Application.Features.Clients;
using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Domain.Interfaces;
using TravelAgency.Booking.Domain.ValueObjects;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;
using BookingEntity = TravelAgency.Booking.Domain.Entities.Booking;

namespace TravelAgency.Booking.UnitTests.Application.Rights;

public class BookingRightsScenarioTests
{
    private static readonly Guid ClientId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherClientId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid FreeClientId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ManagerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid OtherManagerId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid AdminId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid BlockedManagerId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly DateTime Moment = new(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc);
    private const string Phone = "+79991234567";

    [Fact]
    public async Task Queue_IsVisibleAndTakenOnlyWithTakeQueue_AdminPasses()
    {
        var queue = Booking(ClientId, null);
        var own = Booking(OtherClientId, ManagerId);
        var bookings = Repo(queue, own);

        var without = await List(bookings, ManagerId, AppRoles.Manager, [], "queue");
        without.Error.Should().NotBeNull();

        var withRight = await List(bookings, ManagerId, AppRoles.Manager, [ManagerRights.TakeQueue], "queue");
        withRight.Value.Should().ContainSingle(item => item.Id == queue.Id);

        var admin = await List(bookings, AdminId, AppRoles.Admin, ManagerRights.All, "queue");
        admin.Value.Should().ContainSingle(item => item.Id == queue.Id);

        var takeDenied = async () => await Take(bookings, ManagerId, AppRoles.Manager, [], queue);
        await takeDenied.Should().ThrowAsync<ForbiddenException>();

        var taken = await Take(bookings, ManagerId, AppRoles.Manager, [ManagerRights.TakeQueue], queue);
        taken.AssignedManagerId.Should().Be(ManagerId);

        var again = await Take(bookings, ManagerId, AppRoles.Manager, [ManagerRights.TakeQueue], queue);
        again.AssignedManagerId.Should().Be(ManagerId);
    }

    [Fact]
    public async Task ForeignBooking_IsSeenWithOthersClients_AndManagedWithManageForeign()
    {
        var foreign = Booking(ClientId, OtherManagerId);
        foreign.TransitionTo(BookingStatus.InProgress, OtherManagerId);
        var own = Booking(OtherClientId, ManagerId);
        var queue = Booking(FreeClientId, null);
        var bookings = Repo(foreign, own, queue);

        var hidden = await List(bookings, ManagerId, AppRoles.Manager, [], "all");
        hidden.Value.Should().ContainSingle(item => item.Id == own.Id);
        hidden.Value.Should().NotContain(item => item.Id == foreign.Id || item.Id == queue.Id);

        var seen = await List(bookings, ManagerId, AppRoles.Manager, [ManagerRights.OthersClients], "all");
        seen.Value.Should().Contain(item => item.Id == foreign.Id);
        seen.Value.Should().NotContain(item => item.Id == queue.Id);

        var viewDenied = async () => await Get(bookings, ManagerId, AppRoles.Manager, [], foreign.Id);
        await viewDenied.Should().ThrowAsync<ForbiddenException>();
        (await Get(bookings, ManagerId, AppRoles.Manager, [ManagerRights.OthersClients], foreign.Id)).Id
            .Should().Be(foreign.Id);

        var manageDenied = async () => await ChangeStatus(
            bookings, ManagerId, AppRoles.Manager, [ManagerRights.OthersClients], foreign.Id);
        await manageDenied.Should().ThrowAsync<ForbiddenException>();

        var managed = await ChangeStatus(
            bookings, ManagerId, AppRoles.Manager, [ManagerRights.ManageForeignBookings], foreign.Id, BookingStatus.Cancelled);
        managed.Status.Should().Be(BookingStatus.Cancelled);

        var ownStatus = await ChangeStatus(bookings, ManagerId, AppRoles.Manager, [], own.Id, BookingStatus.InProgress);
        ownStatus.Status.Should().Be(BookingStatus.InProgress);

        var queueManage = async () => await ChangeStatus(
            bookings, ManagerId, AppRoles.Manager, [ManagerRights.TakeQueue, ManagerRights.ManageForeignBookings], queue.Id);
        await queueManage.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task Take_DoesNotStealAForeignBooking_EvenWithManageForeign()
    {
        var foreign = Booking(ClientId, OtherManagerId);
        var bookings = Repo(foreign);

        var act = async () => await Take(
            bookings,
            ManagerId,
            AppRoles.Manager,
            [ManagerRights.TakeQueue, ManagerRights.ManageForeignBookings],
            foreign);
        await act.Should().ThrowAsync<ForbiddenException>();
        foreign.AssignedManagerId.Should().Be(OtherManagerId);
    }

    [Fact]
    public async Task ProposalConfirmAndTransfer_FollowOwnOrManageForeign_QueueMustBeTakenFirst()
    {
        var own = Booking(ClientId, ManagerId);
        own.TransitionTo(BookingStatus.InProgress, ManagerId);
        var foreign = Booking(OtherClientId, OtherManagerId);
        foreign.TransitionTo(BookingStatus.InProgress, OtherManagerId);
        var queue = Booking(FreeClientId, null);
        queue.TransitionTo(BookingStatus.InProgress, ManagerId);
        var bookings = Repo(own, foreign, queue);

        (await Propose(bookings, ManagerId, AppRoles.Manager, [], own)).BookingId.Should().Be(own.Id);

        var foreignDenied = async () => await Propose(bookings, ManagerId, AppRoles.Manager, [], foreign);
        await foreignDenied.Should().ThrowAsync<ForbiddenException>();
        (await Propose(bookings, ManagerId, AppRoles.Manager, [ManagerRights.ManageForeignBookings], foreign))
            .BookingId.Should().Be(foreign.Id);

        var queueDenied = async () => await Propose(
            bookings, ManagerId, AppRoles.Manager, [ManagerRights.TakeQueue], queue);
        await queueDenied.Should().ThrowAsync<ForbiddenException>();

        own.AddProposal(ManagerId, Snapshot(own.TourId!.Value), "своё");
        own.TransitionTo(BookingStatus.ProposalSent, ManagerId);
        (await Confirm(bookings, ManagerId, AppRoles.Manager, [], own)).Status.Should().Be(BookingStatus.Confirmed);

        foreign.AddProposal(OtherManagerId, Snapshot(foreign.TourId!.Value), "чужое");
        foreign.TransitionTo(BookingStatus.ProposalSent, OtherManagerId);
        var confirmDenied = async () => await Confirm(bookings, ManagerId, AppRoles.Manager, [], foreign);
        await confirmDenied.Should().ThrowAsync<ForbiddenException>();
        (await Confirm(bookings, ManagerId, AppRoles.Manager, [ManagerRights.ManageForeignBookings], foreign))
            .Status.Should().Be(BookingStatus.Confirmed);

        var identity = Identity();
        identity.Setup(client => client.GetUserRoleAsync(OtherManagerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserRoleLookup(true, AppRoles.Manager));
        identity.Setup(client => client.GetUserRoleAsync(ManagerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserRoleLookup(true, AppRoles.Manager));
        identity.Setup(client => client.GetUserSummaryAsync(OtherManagerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Summary(OtherManagerId, AppRoles.Manager));

        var transferOwn = Booking(ClientId, ManagerId);
        var transferRepo = Repo(transferOwn);
        var transferred = await Assign(
            transferRepo, identity, ManagerId, AppRoles.Manager, [], transferOwn, OtherManagerId);
        transferred.AssignedManagerId.Should().Be(OtherManagerId);

        var foreignOwned = Booking(OtherClientId, OtherManagerId);
        var foreignRepo = Repo(foreignOwned);
        var transferDenied = async () => await Assign(
            foreignRepo, identity, ManagerId, AppRoles.Manager, [], foreignOwned, ManagerId);
        await transferDenied.Should().ThrowAsync<ForbiddenException>();
        (await Assign(
            foreignRepo, identity, ManagerId, AppRoles.Manager, [ManagerRights.ManageForeignBookings], foreignOwned, ManagerId))
            .AssignedManagerId.Should().Be(ManagerId);
    }

    [Fact]
    public async Task BlockedManager_IsRejectedAsTransferTarget_AndIsNotPinnedOnANewBooking()
    {
        var own = Booking(ClientId, ManagerId);
        var bookings = Repo(own);
        var identity = Identity();
        identity.Setup(client => client.GetUserRoleAsync(BlockedManagerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserRoleLookup(true, AppRoles.Manager, true));

        var blocked = async () => await Assign(
            bookings, identity, ManagerId, AppRoles.Manager, [], own, BlockedManagerId);
        var error = await blocked.Should().ThrowAsync<BadRequestException>();
        error.Which.Message.Should().Contain("заблокирован");
        own.AssignedManagerId.Should().Be(ManagerId);

        var createIdentity = Identity();
        createIdentity.Setup(client => client.GetUserRoleAsync(BlockedManagerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserRoleLookup(true, AppRoles.Manager, true));
        var created = await Create(createIdentity, BlockedManagerId);
        created.AssignedManagerId.Should().BeNull();
    }

    [Fact]
    public async Task Clients_OwnAndFreeAreVisible_ForeignNeedsOthersClients_PhoneNeedsAssignmentOrForeignPhones()
    {
        var own = Booking(ClientId, ManagerId);
        var foreign = Booking(OtherClientId, OtherManagerId);
        var free = Booking(FreeClientId, null);
        var leftover = Booking(Guid.Parse("44444444-4444-4444-4444-444444444444"), BlockedManagerId);
        Set(leftover, nameof(BookingEntity.Status), BookingStatus.Closed);

        var bookings = new Mock<IBookingRepository>();
        bookings.Setup(repo => repo.GetAllForManagersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([own, foreign, free, leftover]);
        bookings.Setup(repo => repo.GetByClientIdAsync(ClientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([own]);
        bookings.Setup(repo => repo.GetByClientIdAsync(OtherClientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([foreign]);
        bookings.Setup(repo => repo.GetByClientIdAsync(FreeClientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([free]);
        bookings.Setup(repo => repo.GetByClientIdAsync(leftover.ClientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([leftover]);

        var identity = Identity();
        StubClient(identity, ClientId);
        StubClient(identity, OtherClientId);
        StubClient(identity, FreeClientId);
        StubClient(identity, leftover.ClientId);
        identity.Setup(client => client.GetUsersSummariesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                IdentityUsersRead.Ok(ids.Select(id => id == BlockedManagerId
                    ? Summary(id, AppRoles.Manager, blocked: true)
                    : Summary(id, AppRoles.Manager)).ToList()));

        var without = await ClientList(bookings, identity, ManagerId, AppRoles.Manager, []);
        without.Select(item => item.Id).Should().BeEquivalentTo([ClientId, FreeClientId, leftover.ClientId]);
        without.Should().NotContain(item => item.Id == OtherClientId);
        without.Single(item => item.Id == ClientId).Phone.Should().Be(Phone);
        without.Single(item => item.Id == FreeClientId).Phone.Should().BeNull();

        var hidden = async () => await ClientCard(bookings, identity, ManagerId, AppRoles.Manager, [], OtherClientId);
        await hidden.Should().ThrowAsync<NotFoundException>();

        var seen = await ClientCard(
            bookings, identity, ManagerId, AppRoles.Manager, [ManagerRights.OthersClients], OtherClientId);
        seen.Phone.Should().BeNull();

        var phone = await ClientCard(
            bookings,
            identity,
            ManagerId,
            AppRoles.Manager,
            [ManagerRights.OthersClients, ManagerRights.ForeignPhones],
            OtherClientId);
        phone.Phone.Should().Be(Phone);

        var admin = await ClientList(bookings, identity, AdminId, AppRoles.Admin, ManagerRights.All);
        admin.Select(item => item.Id).Should().Contain(OtherClientId);
        admin.Single(item => item.Id == OtherClientId).Phone.Should().Be(Phone);
    }

    private static async Task<ListResult> List(
        Mock<IBookingRepository> bookings,
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        string assigned)
    {
        try
        {
            var items = await new GetManagerBookingsQueryHandler(User(userId, role, rights), bookings.Object, Identity().Object)
                .Handle(new GetManagerBookingsQuery(assigned), CancellationToken.None);
            return new ListResult(items, null);
        }
        catch (ForbiddenException ex)
        {
            return new ListResult(null, ex);
        }
    }

    private static Task<TravelAgency.Booking.Application.DTOs.BookingDto> Get(
        Mock<IBookingRepository> bookings,
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        Guid bookingId) =>
        new GetBookingByIdQueryHandler(User(userId, role, rights), bookings.Object, Identity().Object)
            .Handle(new GetBookingByIdQuery(bookingId), CancellationToken.None);

    private static Task<TravelAgency.Booking.Application.DTOs.BookingDto> Take(
        Mock<IBookingRepository> bookings,
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        BookingEntity booking) =>
        new TakeBookingCommandHandler(
                User(userId, role, rights),
                bookings.Object,
                Outbox().Object,
                UnitOfWork().Object,
                Identity().Object)
            .Handle(new TakeBookingCommand(booking.Id, new TakeBookingRequest(booking.AssignedManagerId)), CancellationToken.None);

    private static Task<TravelAgency.Booking.Application.DTOs.BookingDto> ChangeStatus(
        Mock<IBookingRepository> bookings,
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        Guid bookingId,
        BookingStatus status = BookingStatus.ProposalSent) =>
        new ChangeBookingStatusCommandHandler(User(userId, role, rights), bookings.Object, Outbox().Object, UnitOfWork().Object)
            .Handle(new ChangeBookingStatusCommand(bookingId, new ChangeBookingStatusRequest(status)), CancellationToken.None);

    private static Task<TravelAgency.Booking.Application.DTOs.ProposalDto> Propose(
        Mock<IBookingRepository> bookings,
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        BookingEntity booking)
    {
        if (booking.SubjectSnapshot is null && booking.TourId is not null)
        {
            booking.AttachSubjectSnapshot(TravelAgency.Booking.Domain.Entities.BookingSubjectSnapshot.Create(
                booking.Id, "Тур", null, null, 7, "Турция", "Описание", 100m, "USD", 7, Moment));
        }

        return new CreateProposalCommandHandler(
                User(userId, role, rights),
                bookings.Object,
                Outbox().Object,
                UnitOfWork().Object)
            .Handle(new CreateProposalCommand(booking.Id, new CreateProposalRequest("заметка")), CancellationToken.None);
    }

    private static Task<TravelAgency.Booking.Application.DTOs.BookingDto> Confirm(
        Mock<IBookingRepository> bookings,
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        BookingEntity booking) =>
        new ConfirmProposalCommandHandler(User(userId, role, rights), bookings.Object, UnitOfWork().Object)
            .Handle(
                new ConfirmProposalCommand(booking.Id, new ConfirmProposalRequest(booking.Proposals.Last().Id)),
                CancellationToken.None);

    private static Task<TravelAgency.Booking.Application.DTOs.BookingDto> Assign(
        Mock<IBookingRepository> bookings,
        Mock<IIdentityGrpcClient> identity,
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        BookingEntity booking,
        Guid targetId) =>
        new AssignManagerCommandHandler(
                User(userId, role, rights),
                bookings.Object,
                Outbox().Object,
                UnitOfWork().Object,
                identity.Object)
            .Handle(
                new AssignManagerCommand(booking.Id, new AssignManagerRequest(targetId, booking.AssignedManagerId, null)),
                CancellationToken.None);

    private static async Task<TravelAgency.Booking.Application.DTOs.BookingDto> Create(
        Mock<IIdentityGrpcClient> identity,
        Guid preferredManagerId)
    {
        var current = User(ClientId, AppRoles.Client, []);
        var bookings = new Mock<IBookingRepository>();
        bookings.Setup(repo => repo.GetPreferredManagerIdAsync(ClientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(preferredManagerId);
        var offerId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var supplier = new Mock<ISupplierGrpcClient>();
        supplier.Setup(client => client.GetOfferSnapshotAsync(
                offerId, true, It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OfferSnapshotResult.Ok(new OfferSnapshotData(
                1, offerId,
                new OfferHotelData(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Отель TR 1", "Турция", "Анталья", 5),
                "Москва", new DateOnly(2026, 3, 24), new DateOnly(2026, 3, 31), 7, 2, [],
                "Стандарт", "AI", "Всё включено", true, [], "91000", null, null, [],
                "available", "available", true, true, "2026-03-10T10:00:00.0000000Z", "2026-03-10T10:00:00.0000000Z",
                new OfferStaffData("scenario", "Сценарий поиска", "OP1", "Оператор Альфа", "ref-op1-a", null))));
        BookingEntity? staged = null;
        bookings.Setup(repo => repo.Stage(It.IsAny<BookingEntity>()))
            .Callback<BookingEntity>(booking => staged = booking);

        var result = await new CreateBookingCommandHandler(
                current,
                bookings.Object,
                supplier.Object,
                Outbox().Object,
                UnitOfWork().Object,
                identity.Object)
            .Handle(new CreateBookingCommand(new CreateBookingRequest(
                OfferId: offerId, Party: new BookingPartyRequest(2, []))), CancellationToken.None);
        staged.Should().NotBeNull();
        return result;
    }

    private static Task<IReadOnlyList<TravelAgency.Booking.Application.DTOs.ClientListItemDto>> ClientList(
        Mock<IBookingRepository> bookings,
        Mock<IIdentityGrpcClient> identity,
        Guid userId,
        string role,
        IReadOnlyList<string> rights) =>
        new ClientCardHandlers(
                User(userId, role, rights),
                bookings.Object,
                Notes().Object,
                identity.Object,
                UnitOfWork().Object)
            .Handle(new GetClientListQuery(), CancellationToken.None);

    private static Task<TravelAgency.Booking.Application.DTOs.ClientCardDto> ClientCard(
        Mock<IBookingRepository> bookings,
        Mock<IIdentityGrpcClient> identity,
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        Guid clientId) =>
        new ClientCardHandlers(
                User(userId, role, rights),
                bookings.Object,
                Notes().Object,
                identity.Object,
                UnitOfWork().Object)
            .Handle(new GetClientCardQuery(clientId.ToString()), CancellationToken.None);

    private static Mock<IBookingRepository> Repo(params BookingEntity[] items)
    {
        var repo = new Mock<IBookingRepository>();
        repo.Setup(r => r.GetAllForManagersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(items);
        foreach (var booking in items)
        {
            repo.Setup(r => r.GetByIdAsync(booking.Id, It.IsAny<CancellationToken>())).ReturnsAsync(booking);
        }

        return repo;
    }

    private static BookingEntity Booking(Guid clientId, Guid? managerId)
    {
        var booking = BookingEntity.Create(clientId, Guid.NewGuid(), null, managerId);
        Set(booking, nameof(BookingEntity.CreatedAt), Moment);
        return booking;
    }

    private static ICurrentUserService User(Guid userId, string role, IReadOnlyList<string> rights)
    {
        var current = new Mock<ICurrentUserService>();
        current.SetupGet(user => user.UserId).Returns(userId);
        current.SetupGet(user => user.Role).Returns(role);
        current.SetupGet(user => user.IsAuthenticated).Returns(true);
        current.SetupGet(user => user.Rights).Returns(rights);
        return current.Object;
    }

    private static Mock<IIdentityGrpcClient> Identity()
    {
        var identity = new Mock<IIdentityGrpcClient>();
        identity.Setup(client => client.GetUserSummaryAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => Summary(id, AppRoles.Manager));
        identity.Setup(client => client.GetUsersSummariesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                IdentityUsersRead.Ok(ids.Select(id => Summary(id, AppRoles.Manager)).ToList()));
        return identity;
    }

    private static void StubClient(Mock<IIdentityGrpcClient> identity, Guid clientId)
    {
        identity.Setup(client => client.ReadCardProfileAsync(clientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdentityCardProfileRead(
                IdentityReadKind.Found,
                new IdentityCardProfile("client@example.com", "Клиент", AppRoles.Client, null)));
        identity.Setup(client => client.ReadUserPhoneAsync(clientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserPhoneRead(IdentityReadKind.Found, Phone));
    }

    private static UserSummary Summary(Guid id, string role, bool blocked = false) =>
        new(id.ToString(), "user@example.com", "Имя", "Фамилия", role, blocked);

    private static Mock<IOutboxMessageRepository> Outbox() => new();

    private static Mock<IUnitOfWork> UnitOfWork()
    {
        var unit = new Mock<IUnitOfWork>();
        unit.Setup(item => item.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        return unit;
    }

    private static Mock<IClientNoteRepository> Notes()
    {
        var notes = new Mock<IClientNoteRepository>();
        notes.Setup(repo => repo.ListByClientAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        return notes;
    }

    private static TourSnapshot Snapshot(Guid tourId) =>
        new(tourId, "Тур", "Описание", 100m, "USD", 7, Moment);

    private static void Set(object target, string name, object? value) =>
        target.GetType().GetProperty(name)!.SetValue(target, value);

    private sealed record ListResult(
        IReadOnlyList<TravelAgency.Booking.Application.DTOs.BookingDto>? Items,
        ForbiddenException? Error)
    {
        public IReadOnlyList<TravelAgency.Booking.Application.DTOs.BookingDto> Value =>
            Items ?? throw new InvalidOperationException("Список не получен.");
    }
}
