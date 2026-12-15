using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TravelAgency.Chat.Application.Features.Messages;
using TravelAgency.Contracts.Grpc.Chat;

namespace TravelAgency.Chat.Infrastructure.GrpcServices;

public sealed class ChatInternalGrpcService(AppendSystemMessageService messages) : ChatInternalService.ChatInternalServiceBase
{
    public override async Task<AppendSystemMessageResponse> AppendSystemMessage(
        AppendSystemMessageRequest request,
        ServerCallContext context)
    {
        try
        {
            var result = await messages.AppendAsync(
                new AppendSystemMessageCommand(
                    request.ClientId,
                    request.EventKey,
                    request.EventType,
                    request.BookingId,
                    request.DataJson,
                    request.OccurredAt),
                context.CancellationToken);

            return new AppendSystemMessageResponse
            {
                MessageId = result.MessageId.ToString("D"),
                Seq = result.Seq,
                Created = result.Created
            };
        }
        catch (InvalidSystemMessageException exception)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, exception.Message));
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            throw new RpcException(new Status(StatusCode.Unavailable, "База чата недоступна."));
        }
    }

    private static bool IsDatabaseFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbUpdateException or NpgsqlException or TimeoutException)
                return true;
        }

        return false;
    }
}
