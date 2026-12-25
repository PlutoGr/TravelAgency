using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TravelAgency.Chat.Application.Features.Messages;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Contracts.Grpc.Chat;

namespace TravelAgency.Chat.Infrastructure.GrpcServices;

public sealed class ChatInternalGrpcService(
    AppendSystemMessageService messages,
    IChatMessageRepository repository) : ChatInternalService.ChatInternalServiceBase
{
    public const int MaxIdsPerCall = 100;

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

    public override async Task<ListReferencedMediaIdsResponse> ListReferencedMediaIds(
        ListReferencedMediaIdsRequest request,
        ServerCallContext context)
    {
        if (request.Ids.Count > MaxIdsPerCall)
        {
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                $"At most {MaxIdsPerCall} ids are allowed."));
        }

        var ids = new List<Guid>();
        var seen = new HashSet<Guid>();
        foreach (var raw in request.Ids)
        {
            if (Guid.TryParse(raw, out var id) && seen.Add(id))
                ids.Add(id);
        }

        try
        {
            var referenced = await repository.ListReferencedMediaIdsAsync(ids, context.CancellationToken);
            var response = new ListReferencedMediaIdsResponse();
            foreach (var id in referenced)
                response.Ids.Add(id.ToString("D"));
            return response;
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
