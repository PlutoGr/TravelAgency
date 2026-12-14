using Grpc.Core;
using Microsoft.Extensions.Logging;
using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.Features.Bookings;
using TravelAgency.Booking.Application.Outbox;
using TravelAgency.Contracts.Grpc.Chat;
using TravelAgency.Shared.Infrastructure.GrpcServices;

namespace TravelAgency.Booking.Infrastructure.GrpcClients;

public sealed class ChatSystemMessageClient : IChatSystemMessageClient
{
    private readonly ChatInternalService.ChatInternalServiceClient _client;
    private readonly IGrpcAuthCallOptionsFactory _callOptionsFactory;
    private readonly ILogger<ChatSystemMessageClient> _logger;

    public ChatSystemMessageClient(
        ChatInternalService.ChatInternalServiceClient client,
        IGrpcAuthCallOptionsFactory callOptionsFactory,
        ILogger<ChatSystemMessageClient> logger)
    {
        _client = client;
        _callOptionsFactory = callOptionsFactory;
        _logger = logger;
    }

    public async Task<SystemMessageAck> AppendAsync(SystemMessageRequest request, CancellationToken ct = default)
    {
        try
        {
            var call = new AppendSystemMessageRequest
            {
                ClientId = request.ClientId.ToString("D"),
                EventKey = request.EventKey,
                EventType = request.EventType,
                BookingId = request.BookingId.ToString("D"),
                DataJson = request.DataJson,
                OccurredAt = BookingCreatedPayload.OccurredAt(request.OccurredAt)
            };
            var response = await _client.AppendSystemMessageAsync(call, _callOptionsFactory.Create(ct));
            return new SystemMessageAck(response.Created);
        }
        catch (RpcException exception) when (IsTransient(exception.StatusCode))
        {
            _logger.LogWarning(
                "Chat временно недоступен для события {EventKey}: {Status}",
                request.EventKey,
                exception.StatusCode);
            throw new ChatDeliveryException(Detail(exception), transient: true, exception);
        }
        catch (RpcException exception)
        {
            _logger.LogWarning(
                "Chat отклонил событие {EventKey}: {Status}",
                request.EventKey,
                exception.StatusCode);
            throw new ChatDeliveryException(Detail(exception), transient: false, exception);
        }
    }

    public static bool IsTransient(StatusCode statusCode) =>
        statusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded;

    private static string Detail(RpcException exception)
    {
        var detail = exception.Status.Detail;
        return string.IsNullOrWhiteSpace(detail) ? exception.StatusCode.ToString() : detail.Trim();
    }
}
