using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Chat.Application.Features.Messages;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Contracts.Grpc.Chat;

namespace TravelAgency.Chat.Infrastructure.GrpcServices;

public sealed class ChatInternalGrpcService(
    AppendSystemMessageService messages,
    IChatMessageRepository repository,
    ChatAccessGuard access) : ChatInternalService.ChatInternalServiceBase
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

    public override async Task<CheckChatAccessResponse> CheckChatAccess(
        CheckChatAccessRequest request,
        ServerCallContext context)
    {
        if (request.ClientIds.Count > MaxIdsPerCall)
        {
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                $"At most {MaxIdsPerCall} ids are allowed."));
        }

        if (!Guid.TryParse(request.UserId, out var userId) || userId == Guid.Empty)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "user_id is required."));

        var rights = request.Rights.ToArray();
        var response = new CheckChatAccessResponse();
        var seen = new HashSet<Guid>();
        try
        {
            foreach (var raw in request.ClientIds)
            {
                if (!Guid.TryParse(raw, out var clientId) || clientId == Guid.Empty || !seen.Add(clientId))
                    continue;

                if (await access.CanAccessAsync(request.Role, userId, rights, clientId, context.CancellationToken))
                    response.AllowedClientIds.Add(clientId.ToString("D"));
            }
        }
        catch (ServiceUnavailableException exception)
        {
            throw new RpcException(new Status(StatusCode.Unavailable, exception.Message));
        }

        return response;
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
