using MediatR;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Booking.Application.DTOs;
using TravelAgency.Booking.Application.Exceptions;
using TravelAgency.Booking.Application.Mapping;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.Interfaces;

namespace TravelAgency.Booking.Application.Features.Favorites.Commands.AddFavorite;

public sealed class AddFavoriteCommandHandler(
    ICurrentUserService currentUser,
    IFavoriteRepository favoriteRepository,
    ISupplierGrpcClient supplierGrpcClient,
    IUnitOfWork unitOfWork)
    : IRequestHandler<AddFavoriteCommand, FavoriteDto>
{
    public async Task<FavoriteDto> Handle(AddFavoriteCommand command, CancellationToken cancellationToken)
    {
        if (command.HotelId == Guid.Empty)
            throw new NotFoundException($"Hotel '{command.HotelId}' was not found.");

        var hotels = await supplierGrpcClient.GetHotelSummariesAsync([command.HotelId], cancellationToken);
        if (hotels.All(hotel => hotel.HotelId != command.HotelId))
            throw new NotFoundException($"Hotel '{command.HotelId}' was not found.");

        var existing = await favoriteRepository.GetByHotelAsync(currentUser.UserId, command.HotelId, cancellationToken);
        if (existing is not null)
            throw new ConflictException($"Hotel '{command.HotelId}' is already in favorites.");

        var favorite = Favorite.CreateForHotel(currentUser.UserId, command.HotelId);
        favoriteRepository.Stage(favorite);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (IsUniqueViolation(ex))
        {
            throw new ConflictException($"Hotel '{command.HotelId}' is already in favorites.");
        }

        return favorite.ToDto();
    }

    private static bool IsUniqueViolation(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var text = current.Message;
            if (text.Contains("unique", StringComparison.OrdinalIgnoreCase)
                || text.Contains("duplicate", StringComparison.OrdinalIgnoreCase)
                || text.Contains("23505", StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
