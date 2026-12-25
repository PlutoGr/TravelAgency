using Grpc.Core;
using Microsoft.Extensions.Logging;
using TravelAgency.Contracts.Grpc.Booking;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Shared.Infrastructure.GrpcServices;

namespace TravelAgency.Identity.Infrastructure.GrpcClients;

public sealed class BookingQueueGrpcClient(
    BookingService.BookingServiceClient client,
    IGrpcAuthCallOptionsFactory callOptionsFactory,
    ILogger<BookingQueueGrpcClient> logger) : IBookingQueueClient
{
    public async Task<BookingCountRead> CountUnfinishedByManagerAsync(
        Guid managerId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await client.CountUnfinishedBookingsAsync(
                new CountUnfinishedBookingsRequest { ManagerId = managerId.ToString() },
                callOptionsFactory.Create(cancellationToken));
            return BookingCountRead.Ok(response.Count);
        }
        catch (RpcException ex)
        {
            logger.LogWarning(ex, "gRPC CountUnfinishedBookings failed for manager {ManagerId}", managerId);
            return BookingCountRead.Unavailable();
        }
    }

    public async Task<BookingReturnRead> ReturnManagerBookingsAsync(
        Guid managerId,
        Guid operationId,
        Guid changedByUserId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await client.ReturnManagerBookingsToQueueAsync(
                new ReturnManagerBookingsToQueueRequest
                {
                    ManagerId = managerId.ToString(),
                    OperationId = operationId.ToString(),
                    ChangedByUserId = changedByUserId.ToString()
                },
                callOptionsFactory.Create(cancellationToken));
            return BookingReturnRead.Ok(response.ReturnedCount);
        }
        catch (RpcException ex)
        {
            logger.LogWarning(
                ex,
                "gRPC ReturnManagerBookingsToQueue failed for manager {ManagerId} operation {OperationId}",
                managerId,
                operationId);
            return BookingReturnRead.Unavailable();
        }
    }

    public async Task<BookingCountRead> CountUnfinishedQueueAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await client.CountUnfinishedQueueBookingsAsync(
                new CountUnfinishedQueueBookingsRequest(),
                callOptionsFactory.Create(cancellationToken));
            return BookingCountRead.Ok(response.Count);
        }
        catch (RpcException ex)
        {
            logger.LogWarning(ex, "gRPC CountUnfinishedQueueBookings failed");
            return BookingCountRead.Unavailable();
        }
    }
}
