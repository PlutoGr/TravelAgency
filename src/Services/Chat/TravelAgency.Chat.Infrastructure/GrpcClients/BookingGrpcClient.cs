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
}
