using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.Exceptions;
using TravelAgency.Booking.Application.Features.Favorites.Commands.AddFavorite;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.Interfaces;

namespace TravelAgency.Booking.UnitTests.Application.Commands;

public class AddFavoriteCommandHandlerTests
{
    private readonly Mock<ICurrentUserService> _currentUserMock = new();
    private readonly Mock<IFavoriteRepository> _favoriteRepoMock = new();
    private readonly Mock<ISupplierGrpcClient> _supplierMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly AddFavoriteCommandHandler _handler;

    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid HotelId = Guid.NewGuid();

    public AddFavoriteCommandHandlerTests()
    {
        _currentUserMock.Setup(u => u.UserId).Returns(UserId);
        _supplierMock
            .Setup(s => s.GetHotelSummariesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new OfferHotelData(HotelId, "Отель", "Турция", "Анталья", 5)]);

        _handler = new AddFavoriteCommandHandler(
            _currentUserMock.Object,
            _favoriteRepoMock.Object,
            _supplierMock.Object,
            _unitOfWorkMock.Object);
    }

    [Fact]
    public async Task Handle_NewFavorite_ShouldStageFavorite()
    {
        _favoriteRepoMock.Setup(r => r.GetByHotelAsync(UserId, HotelId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Favorite?)null);

        var result = await _handler.Handle(new AddFavoriteCommand(HotelId), CancellationToken.None);

        result.Should().NotBeNull();
        result.UserId.Should().Be(UserId);
        result.HotelId.Should().Be(HotelId);

        _favoriteRepoMock.Verify(r => r.Stage(It.IsAny<Favorite>()), Times.Once);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WhenHotelNotFound_ShouldThrowNotFoundException()
    {
        _supplierMock
            .Setup(s => s.GetHotelSummariesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var act = async () => await _handler.Handle(new AddFavoriteCommand(HotelId), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_EmptyHotelId_ShouldThrowNotFoundWithoutCallingSupplier()
    {
        var act = async () => await _handler.Handle(new AddFavoriteCommand(Guid.Empty), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
        _supplierMock.Verify(
            s => s.GetHotelSummariesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_DuplicateFavorite_ShouldThrowConflictException()
    {
        var existingFavorite = Favorite.CreateForHotel(UserId, HotelId);

        _favoriteRepoMock.Setup(r => r.GetByHotelAsync(UserId, HotelId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingFavorite);

        var act = async () => await _handler.Handle(new AddFavoriteCommand(HotelId), CancellationToken.None);

        await act.Should().ThrowAsync<ConflictException>()
            .WithMessage("*already in favorites*");
    }
}
