using System.Globalization;
using Grpc.Core;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Domain.Interfaces;
using TravelAgency.Contracts.Grpc.Booking;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Booking.Infrastructure.GrpcServices;

/// <summary>
/// gRPC service to validate booking access for internal service-to-service calls (e.g. Chat).
/// </summary>
public sealed class BookingGrpcService : BookingService.BookingServiceBase
{
    private readonly IBookingRepository _bookingRepository;
    private readonly IIdentityGrpcClient _identityGrpcClient;

    public BookingGrpcService(IBookingRepository bookingRepository, IIdentityGrpcClient identityGrpcClient)
    {
        _bookingRepository = bookingRepository;
        _identityGrpcClient = identityGrpcClient;
    }

    public override async Task<ValidateBookingAccessResponse> ValidateBookingAccess(
        ValidateBookingAccessRequest request,
        ServerCallContext context)
    {
        if (!TryParseIds(request.BookingId, request.UserId, out var bookingId, out var userId))
            return Denied();

        var booking = await _bookingRepository.GetByIdAsync(bookingId, context.CancellationToken);
        if (booking == null)
            return Denied();

        if (booking.ClientId == userId)
            return new ValidateBookingAccessResponse { HasAccess = true, CanWrite = true };

        var userSummary = await _identityGrpcClient.GetUserSummaryAsync(userId, context.CancellationToken);
        if (userSummary == null)
            return Denied();

        if (userSummary.Role == AppRoles.Admin)
            return new ValidateBookingAccessResponse { HasAccess = true, CanWrite = true };

        if (userSummary.Role == AppRoles.Manager)
        {
            return new ValidateBookingAccessResponse
            {
                HasAccess = true,
                CanWrite = booking.AssignedManagerId == userId
            };
        }

        return Denied();
    }

    public override async Task<GetBookingAssignmentResponse> GetBookingAssignment(
        GetBookingAssignmentRequest request,
        ServerCallContext context)
    {
        if (!Guid.TryParse(request.BookingId, out var bookingId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "booking_id is invalid."));

        var booking = await _bookingRepository.GetByIdAsync(bookingId, context.CancellationToken);
        if (booking == null)
            throw new RpcException(new Status(StatusCode.NotFound, "Booking was not found."));

        var response = new GetBookingAssignmentResponse
        {
            ClientId = booking.ClientId.ToString(),
            AssignedManagerId = booking.AssignedManagerId?.ToString() ?? string.Empty
        };

        var seen = new HashSet<Guid>();
        foreach (var entry in booking.AssignmentHistory.OrderBy(h => h.ChangedAt).ThenBy(h => h.Id))
        {
            AddPrevious(response, seen, booking.AssignedManagerId, entry.PreviousManagerId);
            AddPrevious(response, seen, booking.AssignedManagerId, entry.NewManagerId);
        }

        return response;
    }

    public override async Task<ListManagerClientIdsResponse> ListManagerClientIds(
        ListManagerClientIdsRequest request,
        ServerCallContext context)
    {
        if (!Guid.TryParse(request.ManagerId, out var managerId) || managerId == Guid.Empty)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "manager_id is invalid."));

        var clientIds = await _bookingRepository.ListClientIdsByManagerAsync(managerId, context.CancellationToken);
        var response = new ListManagerClientIdsResponse();
        foreach (var clientId in clientIds)
            response.ClientIds.Add(clientId.ToString());

        return response;
    }

    public const int MaxClientIds = 100;

    public override async Task<GetClientBookingsResponse> GetClientBookings(
        GetClientBookingsRequest request,
        ServerCallContext context)
    {
        if (request.ClientIds.Count > MaxClientIds)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "At most 100 client ids."));

        var clientIds = new List<Guid>(request.ClientIds.Count);
        foreach (var raw in request.ClientIds)
        {
            if (!Guid.TryParse(raw, out var clientId) || clientId == Guid.Empty)
                throw new RpcException(new Status(StatusCode.InvalidArgument, "client_id is invalid."));

            clientIds.Add(clientId);
        }

        var bookings = await _bookingRepository.ListClientBookingsAsync(clientIds, context.CancellationToken);
        var response = new GetClientBookingsResponse();
        foreach (var booking in bookings)
        {
            response.Bookings.Add(new ClientBookingItem
            {
                BookingId = booking.Id.ToString(),
                ClientId = booking.ClientId.ToString(),
                Status = booking.Status.ToString(),
                AssignedManagerId = booking.AssignedManagerId?.ToString() ?? string.Empty,
                CreatedAt = FormatUtc(booking.CreatedAt)
            });
        }

        return response;
    }

    private static string FormatUtc(DateTime value)
    {
        var utc = value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
        return utc.ToString("o", CultureInfo.InvariantCulture);
    }

    private static void AddPrevious(
        GetBookingAssignmentResponse response,
        HashSet<Guid> seen,
        Guid? currentManagerId,
        Guid? managerId)
    {
        if (managerId is not Guid id || id == Guid.Empty || id == currentManagerId)
            return;

        if (seen.Add(id))
            response.PreviousManagerIds.Add(id.ToString());
    }

    private static bool TryParseIds(string bookingId, string userId, out Guid parsedBookingId, out Guid parsedUserId)
    {
        var bookingOk = Guid.TryParse(bookingId, out parsedBookingId);
        var userOk = Guid.TryParse(userId, out parsedUserId);
        return bookingOk && userOk;
    }

    private static ValidateBookingAccessResponse Denied() =>
        new() { HasAccess = false, CanWrite = false };
}
