using System.Globalization;
using Microsoft.Extensions.Logging;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Contracts.Grpc.Booking;
using TravelAgency.Shared.Infrastructure.GrpcServices;

namespace TravelAgency.Chat.Infrastructure.GrpcClients;

/// <summary>
/// gRPC client for validating booking access via the Booking service.
/// Uses x-internal-auth header for service-to-service authentication.
/// </summary>
public sealed class BookingGrpcClient : IBookingGrpcClient
{
    private readonly BookingService.BookingServiceClient _client;
    private readonly IGrpcAuthCallOptionsFactory _callOptionsFactory;
    private readonly ILogger<BookingGrpcClient> _logger;

    public BookingGrpcClient(BookingService.BookingServiceClient client, IGrpcAuthCallOptionsFactory callOptionsFactory, ILogger<BookingGrpcClient> logger)
    {
        _client = client;
        _callOptionsFactory = callOptionsFactory;
        _logger = logger;
    }

    public async Task<bool> ValidateBookingAccessAsync(Guid bookingId, Guid userId, CancellationToken ct = default)
    {
        var response = await ValidateAsync(bookingId, userId, ct);
        return response?.HasAccess ?? false;
    }

    public async Task<bool> CanWriteBookingAsync(Guid bookingId, Guid userId, CancellationToken ct = default)
    {
        var response = await ValidateAsync(bookingId, userId, ct);
        if (response is null)
            return false;

        // Старый Booking не присылает поле. Тогда право писать совпадает с has_access.
        return response.HasCanWrite ? response.CanWrite : response.HasAccess;
    }

    private async Task<ValidateBookingAccessResponse?> ValidateAsync(Guid bookingId, Guid userId, CancellationToken ct)
    {
        try
        {
            var request = new ValidateBookingAccessRequest
            {
                BookingId = bookingId.ToString(),
                UserId = userId.ToString()
            };
            var callOptions = _callOptionsFactory.Create(ct);
            return await _client.ValidateBookingAccessAsync(request, callOptions);
        }
        catch (Grpc.Core.RpcException ex)
        {
            _logger.LogWarning(ex, "gRPC call to Booking service failed for booking {BookingId}, user {UserId}", bookingId, userId);
            return null;
        }
    }

    public async Task<Guid?> GetBookingClientIdAsync(Guid bookingId, CancellationToken ct = default)
    {
        try
        {
            var request = new GetBookingAssignmentRequest { BookingId = bookingId.ToString() };
            var response = await _client.GetBookingAssignmentAsync(request, _callOptionsFactory.Create(ct));
            return Guid.TryParse(response.ClientId, out var clientId) && clientId != Guid.Empty
                ? clientId
                : null;
        }
        catch (Grpc.Core.RpcException ex)
        {
            _logger.LogWarning(ex, "gRPC GetBookingAssignment failed for booking {BookingId}", bookingId);
            return null;
        }
    }

    public async Task<RemoteList<Guid>> ListManagerClientIdsAsync(Guid managerId, CancellationToken ct = default)
    {
        try
        {
            var response = await _client.ListManagerClientIdsAsync(
                new ListManagerClientIdsRequest { ManagerId = managerId.ToString() },
                _callOptionsFactory.Create(ct));

            var ids = new List<Guid>(response.ClientIds.Count);
            foreach (var raw in response.ClientIds)
            {
                if (Guid.TryParse(raw, out var clientId) && clientId != Guid.Empty)
                    ids.Add(clientId);
            }

            return RemoteList<Guid>.Ok(ids);
        }
        catch (Grpc.Core.RpcException ex)
        {
            _logger.LogWarning(ex, "gRPC ListManagerClientIds failed for manager {ManagerId}", managerId);
            return RemoteList<Guid>.Unavailable();
        }
    }

    public async Task<RemoteList<ClientBookingSnapshot>> GetClientBookingsAsync(
        IReadOnlyCollection<Guid> clientIds,
        CancellationToken ct = default)
    {
        if (clientIds.Count == 0)
            return RemoteList<ClientBookingSnapshot>.Ok([]);

        try
        {
            var request = new GetClientBookingsRequest();
            foreach (var clientId in clientIds.Distinct())
                request.ClientIds.Add(clientId.ToString());

            var response = await _client.GetClientBookingsAsync(request, _callOptionsFactory.Create(ct));
            var items = new List<ClientBookingSnapshot>(response.Bookings.Count);
            foreach (var booking in response.Bookings)
            {
                if (!Guid.TryParse(booking.BookingId, out var bookingId) || bookingId == Guid.Empty)
                    continue;
                if (!Guid.TryParse(booking.ClientId, out var clientId) || clientId == Guid.Empty)
                    continue;
                if (!DateTime.TryParse(
                        booking.CreatedAt,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind,
                        out var createdAt))
                    continue;

                var createdUtc = createdAt.Kind == DateTimeKind.Utc
                    ? createdAt
                    : createdAt.ToUniversalTime();
                Guid? managerId = Guid.TryParse(booking.AssignedManagerId, out var parsed) && parsed != Guid.Empty
                    ? parsed
                    : null;

                items.Add(new ClientBookingSnapshot(
                    bookingId,
                    clientId,
                    booking.Status ?? string.Empty,
                    managerId,
                    createdUtc));
            }

            return RemoteList<ClientBookingSnapshot>.Ok(items);
        }
        catch (Grpc.Core.RpcException ex)
        {
            _logger.LogWarning(ex, "gRPC GetClientBookings failed");
            return RemoteList<ClientBookingSnapshot>.Unavailable();
        }
    }

    public async Task<BookingClientLink> GetBookingClientAsync(Guid bookingId, CancellationToken ct = default)
    {
        try
        {
            var response = await _client.GetBookingAssignmentAsync(
                new GetBookingAssignmentRequest { BookingId = bookingId.ToString() },
                _callOptionsFactory.Create(ct));

            if (!Guid.TryParse(response.ClientId, out var clientId) || clientId == Guid.Empty)
                return new BookingClientLink(BookingClientStatus.NotFound, null);

            return new BookingClientLink(BookingClientStatus.Found, clientId);
        }
        catch (Grpc.Core.RpcException ex) when (ex.StatusCode is Grpc.Core.StatusCode.NotFound or Grpc.Core.StatusCode.InvalidArgument)
        {
            return new BookingClientLink(BookingClientStatus.NotFound, null);
        }
        catch (Grpc.Core.RpcException ex)
        {
            _logger.LogWarning(ex, "gRPC GetBookingAssignment failed for booking {BookingId}", bookingId);
            return new BookingClientLink(BookingClientStatus.Unavailable, null);
        }
    }
}
