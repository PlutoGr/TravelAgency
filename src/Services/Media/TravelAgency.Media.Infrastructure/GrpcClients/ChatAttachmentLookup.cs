using Grpc.Core;
using Microsoft.Extensions.Logging;
using TravelAgency.Contracts.Grpc.Chat;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Shared.Infrastructure.GrpcServices;

namespace TravelAgency.Media.Infrastructure.GrpcClients;

public sealed class ChatAttachmentLookup(
    ChatInternalService.ChatInternalServiceClient client,
    IGrpcAuthCallOptionsFactory callOptions,
    ILogger<ChatAttachmentLookup> logger) : IChatAttachmentLookup
{
    public const int MaxIdsPerCall = 100;

    public async Task<IReadOnlySet<Guid>> ListReferencedAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct)
    {
        var found = new HashSet<Guid>();
        if (ids.Count == 0)
            return found;

        try
        {
            foreach (var chunk in ids.Where(id => id != Guid.Empty).Distinct().Chunk(MaxIdsPerCall))
            {
                var request = new ListReferencedMediaIdsRequest();
                foreach (var id in chunk)
                    request.Ids.Add(id.ToString("D"));

                var response = await client.ListReferencedMediaIdsAsync(request, callOptions.Create(ct));
                foreach (var raw in response.Ids)
                {
                    if (Guid.TryParse(raw, out var id))
                        found.Add(id);
                }
            }

            return found;
        }
        catch (RpcException ex)
        {
            logger.LogWarning("ListReferencedMediaIds завершился {StatusCode}", ex.StatusCode);
            throw new ChatDirectoryUnavailableException("Chat is unavailable.");
        }
    }
}
